using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Services;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The heart of live monitoring: the worker that takes one path at a time from AnalysisQueue, reads the file as it is now,
/// asks ChangeTracker whether that is a real change, and reports it. It trusts neither events nor scans, only the file itself,
/// which is why a duplicate, reordered or lost event ends in the same result.
/// It also decides what to do when the read does not work: a locked or still-changing file is put back on the queue with a delay
/// (RetryPolicy decides how long and how often) without holding up the other files, and a path that turns out to be a directory
/// that was renamed or removed makes it request a scan, because the watcher does not report the files inside.
/// There is exactly one analyzer on purpose, so two analyses of the same path can never race each other.
/// A verified change is written to the console log and then handed to every registered detector (IFileChangeDetector), which examine it and
/// return signals: evidence such as "the entropy rose sharply". The analyzer logs each signal as a warning and hands it to SignalQueue; it does not
/// decide whether an attack is happening (that is the job of the risk score, RiskEvaluator). A detector that fails is logged and skipped, so it cannot
/// hide what the others found.
/// </summary>
public sealed class FileChangeAnalyzer(
    AnalysisQueue queue,
    IFileContentReader reader,
    ChangeTracker tracker,
    IEnumerable<IFileChangeDetector> detectors,
    SignalQueue signals,
    SuffixRenameGrace renameGrace,
    RetryPolicy retryPolicy,
    ReconciliationTrigger trigger,
    TimeProvider timeProvider,
    ILogger<FileChangeAnalyzer> logger)
{
    /// <summary>
    /// Analyses one request and returns the change it found, or null when there is nothing to report.
    /// </summary>
    public async Task<FileChange?> ProcessAsync(AnalysisRequest request, CancellationToken cancellationToken = default)
    {
        var result = await reader.ReadAsync(request.Path, cancellationToken);

        switch (result.Status)
        {
            case FileReadStatus.Locked:
            case FileReadStatus.Unstable:
                ScheduleRetryOrGiveUp(request, result.Status);
                return null;

            case FileReadStatus.AccessDenied:
            case FileReadStatus.Failed:
                logger.LogWarning("Could not read {Path} ({Status}). The next scan will try again.", request.Path, result.Status);
                return null;

            case FileReadStatus.IsDirectory:
                // A renamed directory moved all its files, and the watcher does not list them.
                if (request.OldPath is not null)
                {
                    trigger.Request(ScanReasons.DirectoryRenamedOrDeleted);
                }

                return null;
        }

        var change = tracker.Apply(request.Path, request.OldPath, result, timeProvider.GetUtcNow());

        if (result.Status == FileReadStatus.NotFound)
        {
            if (request.OldPath is not null)
            {
                // The new path is already gone again; whatever the old path holds still has to be looked at.
                queue.Enqueue(new AnalysisRequest(request.OldPath, null, request.Source));
            }

            if (change is null && tracker.HasKnownFilesUnder(request.Path))
            {
                trigger.Request(ScanReasons.DirectoryRenamedOrDeleted);
            }
        }

        return change;
    }

    /// <summary>
    /// The analyzer's loop: takes requests one by one until FileGuard is stopped. A problem with one request is logged
    /// and that request is dropped, because the next scan will find the file again; it never stops the loop.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var request = await queue.DequeueAsync(cancellationToken);
                var change = await ProcessAsync(request, cancellationToken);

                if (change is not null)
                {
                    // Debug, not Information: every created, modified, renamed or deleted file (Word lock files, temp files) would
                    // otherwise scroll past on the console. Alerts and warnings are still shown.
                    logger.LogDebug("{Description}", Describe(change));
                    ReportSignals(change, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Analysing a file failed; the next scan will look at it again.");
            }
        }
    }

    /// <summary>
    /// Runs every detector on the change, logs what they found as warnings and passes the signals on to the risk score.
    /// A failing detector is logged and the others still run.
    /// </summary>
    private void ReportSignals(FileChange change, CancellationToken cancellationToken)
    {
        foreach (var detector in detectors)
        {
            try
            {
                foreach (var signal in detector.Inspect(change))
                {
                    var description = Describe(signal, change);

                    // A suffix change that rests on the rename alone may be a safe save (Word); it is decided on after a short wait.
                    if (signal is SuspiciousSuffixSignal suffixSignal && renameGrace.TryHold(suffixSignal, description, cancellationToken))
                    {
                        continue;
                    }

                    logger.LogWarning("{Description}", description);
                    signals.Publish(signal);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The detector {Detector} failed on {Path}.", detector.GetType().Name, change.Path);
            }
        }
    }

    private void ScheduleRetryOrGiveUp(AnalysisRequest request, FileReadStatus status)
    {
        var attemptsMade = request.Attempt + 1;
        var delay = retryPolicy.NextDelay(attemptsMade);

        if (delay is null)
        {
            logger.LogWarning(
                "Could not verify {Path}: it stayed {Status} after {Attempts} attempts. The next scan will try again.",
                request.Path, status, attemptsMade);
            return;
        }

        queue.ScheduleRetry(request with { Attempt = attemptsMade }, delay.Value);
    }

    private static string Describe(FileChange change) => change.Type switch
    {
        ChangeType.Renamed => $"Renamed: {change.OldPath} -> {change.Path}",
        _ => $"{change.Type}: {change.Path}",
    };

    /// <summary>
    /// The warning the user reads for one piece of evidence: what kind it is, which file (its name only; the full paths are in the alerts),
    /// and what happened to it, for example "Suspicious suffix: report.docx.wncry (renamed)". Nothing else, so the line stays short.
    /// </summary>
    private static string Describe(DetectionSignal signal, FileChange change) => signal switch
    {
        EntropyIncreaseSignal s => $"Entropy increase: {NameOf(s.Path)} ({WordFor(change.Type)})",
        SuspiciousSuffixSignal s => $"Suspicious suffix: {NameOf(s.Path)} ({WordFor(change.Type)})",
        RansomNoteSignal s => $"Ransom-note-like file name: {NameOf(s.Path)} ({WordFor(change.Type)})",
        CanarySignal s => $"Canary file: {NameOf(s.Path)} ({(s.Type == ChangeType.Created ? "replaced" : WordFor(s.Type))})",
        _ => $"{signal.GetType().Name}: {NameOf(signal.Path)} ({WordFor(change.Type)})",
    };

    private static string NameOf(string path) => Path.GetFileName(path);

    private static string WordFor(ChangeType type) => type switch
    {
        ChangeType.Created => "created",
        ChangeType.Modified => "modified",
        ChangeType.Renamed => "renamed",
        ChangeType.Deleted => "deleted",
        _ => type.ToString().ToLowerInvariant(),
    };
}
