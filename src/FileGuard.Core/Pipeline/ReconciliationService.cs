using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The safety net under the file system watcher. A watcher can miss events (its buffer overflows, a directory is replaced,
/// FileGuard was not running), so this service regularly lists the monitored directories again and compares the listing with what ChangeTracker knows.
/// It does not judge anything itself: for every path that looks different, new or missing it puts a request on the scan lane of AnalysisQueue,
/// and the analyzer does the actual comparison, exactly as for a watcher event.
/// It has two parts. A timer asks for a cheap scan (sizes and modification times) at a regular interval and for a thorough scan
/// (every file read again) less often. A loop waits on ReconciliationTrigger and runs one scan at a time, combining requests that arrive together
/// and keeping a minimum pause between scans, so a storm of problems cannot keep the disk busy.
/// </summary>
public sealed class ReconciliationService(
    IFileEnumerator enumerator,
    ChangeTracker tracker,
    AnalysisQueue queue,
    ReconciliationTrigger trigger,
    RawEventQueue events,
    FileGuardSettings settings,
    TimeProvider timeProvider,
    ILogger<ReconciliationService> logger)
{
    /// <summary>
    /// Runs one scan: lists the monitored directories, finds the paths that need a closer look, and queues them for the analyzer.
    /// Returns how many paths were queued.
    /// </summary>
    /// <param name="fullRehash">True to queue every file, so that even a change that kept the size and timestamp is found.</param>
    public async Task<int> ScanOnceAsync(bool fullRehash, CancellationToken cancellationToken = default)
    {
        var scan = await Task.Run(() => enumerator.Enumerate(settings.MonitoredDirectories), cancellationToken);
        var paths = tracker.FindPathsToRecheck(scan, fullRehash);

        foreach (var path in paths)
        {
            queue.Enqueue(new AnalysisRequest(path, null, AnalysisSource.Scan));
        }

        foreach (var unreadable in scan.UnreadableDirectories)
        {
            logger.LogWarning("The scan could not list {Directory}: {Reason}", unreadable.Path, unreadable.Reason);
        }

        return paths.Count;
    }

    /// <summary>
    /// Runs the timer and the scan loop until FileGuard is stopped. If either part fails, the failure is passed on so FileGuard does not keep running blind.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var timerLoop = RunTimerAsync(cancellationToken);
        var scanLoop = RunScanLoopAsync(cancellationToken);

        var finished = await Task.WhenAny(timerLoop, scanLoop);
        await finished;
    }

    private async Task RunTimerAsync(CancellationToken cancellationToken)
    {
        var reconciliation = settings.Reconciliation;
        var lastFullRehash = timeProvider.GetUtcNow();

        try
        {
            using var timer = new PeriodicTimer(reconciliation.MetadataScanInterval, timeProvider);

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var now = timeProvider.GetUtcNow();

                if (now - lastFullRehash >= reconciliation.FullRehashInterval)
                {
                    lastFullRehash = now;
                    trigger.Request(ScanReasons.PeriodicFullRehash);
                }
                else
                {
                    trigger.Request(ScanReasons.Periodic);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
    }

    private async Task RunScanLoopAsync(CancellationToken cancellationToken)
    {
        var reconciliation = settings.Reconciliation;

        try
        {
            while (true)
            {
                var reasons = await trigger.WaitAsync(cancellationToken);
                var fullRehash = reasons.HasFlag(ScanReasons.PeriodicFullRehash)
                    || (reasons.HasFlag(ScanReasons.Startup) && reconciliation.FullRehashOnStartup);

                logger.LogInformation(
                    "Scan started ({Mode}). Reasons: {Reasons}. Events dropped so far: {Dropped}.",
                    fullRehash ? "all files re-read" : "sizes and times only", reasons, events.DroppedCount);

                try
                {
                    var queued = await ScanOnceAsync(fullRehash, cancellationToken);
                    logger.LogInformation("Scan finished: {Count} path(s) queued for checking.", queued);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The scan failed and will be repeated.");

                    // A failed thorough scan is repeated as a thorough scan, so the request to read every file is not lost.
                    trigger.Request(fullRehash
                        ? ScanReasons.PreviousScanFailed | ScanReasons.PeriodicFullRehash
                        : ScanReasons.PreviousScanFailed);
                }

                await Task.Delay(reconciliation.MinimumGapBetweenScans, timeProvider, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
    }
}
