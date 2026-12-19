using System.Globalization;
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
                    logger.LogInformation("{Description}", Describe(change));
                    ReportSignals(change);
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
    private void ReportSignals(FileChange change)
    {
        foreach (var detector in detectors)
        {
            try
            {
                foreach (var signal in detector.Inspect(change))
                {
                    logger.LogWarning("{Description}", Describe(signal));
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

    private static string Describe(DetectionSignal signal) => signal switch
    {
        EntropyIncreaseSignal s => string.Create(CultureInfo.InvariantCulture,
            $"Entropy increase: {s.Path} ({s.BaselineEntropy:F2} -> {s.CurrentEntropy:F2} bits per byte, +{s.Increase:F2})"),
        SuspiciousSuffixSignal s => $"Suspicious suffix: {s.Path} ({DescribeSuffix(s)})",
        RansomNoteSignal s => $"Ransom-note-like file name: {s.Path} (matches '{s.Pattern}')",
        CanarySignal s => DescribeCanary(s),
        _ => $"{signal.GetType().Name}: {signal.Path}",
    };

    private static string DescribeCanary(CanarySignal signal) => signal.Type switch
    {
        ChangeType.Renamed => $"Canary file renamed: {signal.OldPath} -> {signal.Path}",
        ChangeType.Deleted => $"Canary file deleted: {signal.Path}",
        ChangeType.Created => $"Canary file replaced with different content: {signal.Path}",
        _ => $"Canary file modified: {signal.Path}",
    };

    private static string DescribeSuffix(SuspiciousSuffixSignal signal)
    {
        var descriptions = new List<string>();

        if (signal.MatchedRules.HasFlag(SuffixRules.OnSuspiciousList))
        {
            descriptions.Add($"{signal.Suffix} is on the suspicious list");
        }

        if (signal.MatchedRules.HasFlag(SuffixRules.ChangedOnRename))
        {
            descriptions.Add($"changed from '{signal.OldSuffix}' to '{signal.Suffix}' by a rename");
        }

        return string.Join("; ", descriptions);
    }
}
