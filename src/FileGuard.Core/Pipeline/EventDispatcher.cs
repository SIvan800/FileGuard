using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The first stop for every file system event, and the link between the raw event queue and the analysis queue.
/// It reads the events that WatcherSource put into RawEventQueue and does two things with each, both without touching any file.
/// First it hands the event to FileActivityMonitor, which counts it in the sliding windows; this happens at once, so an abnormal rate of activity
/// is noticed even when the analysis of the files is still catching up, and a signal that comes back is written to the console log
/// and handed to SignalQueue, where the risk score picks it up.
/// Then it turns the event into a "look at this path" request in the live lane of AnalysisQueue.
/// It does only translation and counting, so it keeps up with even a burst of events and the watcher's queue never backs up behind slow analysis.
/// It does not try to tell files from directories (an event does not say); the analyzer finds that out when it looks.
/// </summary>
public sealed class EventDispatcher(
    RawEventQueue events,
    AnalysisQueue analysisQueue,
    FileActivityMonitor activityMonitor,
    SignalQueue signals,
    ILogger<EventDispatcher> logger)
{
    /// <summary>
    /// Handles one event: counts it in the activity windows and queues the path for analysis. Only a rename carries an old path.
    /// </summary>
    public void Dispatch(FileSystemEvent fileSystemEvent)
    {
        foreach (var signal in activityMonitor.Record(fileSystemEvent))
        {
            logger.LogWarning("{Description}", Describe(signal));
            signals.Publish(signal);
        }

        var oldPath = fileSystemEvent.Type == FileSystemEventType.Renamed ? fileSystemEvent.OldPath : null;
        analysisQueue.Enqueue(new AnalysisRequest(fileSystemEvent.Path, oldPath, AnalysisSource.Live));
    }

    /// <summary>
    /// The dispatcher's loop: keeps dispatching events until FileGuard is stopped.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var fileSystemEvent in events.Reader.ReadAllAsync(cancellationToken))
            {
                Dispatch(fileSystemEvent);
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
    }

    private static string Describe(FileActivitySignal signal)
    {
        var kinds = new[]
        {
            (Count: signal.FilesByType[FileSystemEventType.Changed], Word: "modified"),
            (Count: signal.FilesByType[FileSystemEventType.Created], Word: "created"),
            (Count: signal.FilesByType[FileSystemEventType.Renamed], Word: "renamed"),
            (Count: signal.FilesByType[FileSystemEventType.Deleted], Word: "deleted"),
        };

        var breakdown = string.Join(", ", kinds.Where(kind => kind.Count > 0).Select(kind => $"{kind.Count} {kind.Word}"));

        return $"File activity: {signal.DistinctFiles} files in {FileActivityRule.DescribeWindow(signal.Window)} (limit {signal.Threshold})"
            + (breakdown.Length > 0 ? $": {breakdown}" : string.Empty);
    }
}
