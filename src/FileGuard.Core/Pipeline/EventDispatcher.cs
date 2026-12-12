using FileGuard.Core.Models;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The link between the two queues. It reads the file system events that WatcherSource put into RawEventQueue
/// and turns each into a "look at this path" request on AnalysisQueue, in the live lane.
/// It does no file access and no thinking, only translation, so it keeps up with even a burst of events
/// and the watcher's queue never backs up behind slow analysis.
/// It does not try to tell files from directories (an event does not say); the analyzer finds that out when it looks.
/// </summary>
public sealed class EventDispatcher(RawEventQueue events, AnalysisQueue analysisQueue)
{
    /// <summary>
    /// Turns one event into a request. Only a rename carries an old path.
    /// </summary>
    public void Dispatch(FileSystemEvent fileSystemEvent)
    {
        var oldPath = fileSystemEvent.Kind == FileSystemEventKind.Renamed ? fileSystemEvent.OldPath : null;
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
}
