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
/// For now a verified change is written to the console log; the detectors of the coming weeks will examine it from here.
/// </summary>
public sealed class FileChangeAnalyzer(
    AnalysisQueue queue,
    IFileContentReader reader,
    ChangeTracker tracker,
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
}
