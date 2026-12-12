using System.Threading.Channels;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The first queue of the monitoring pipeline: the buffer between the file system watcher and EventDispatcher.
/// It exists because the operating system calls the watcher's handlers on its own threads and expects an immediate return;
/// if the handler were slow, the watcher's internal buffer would overflow and events would be lost.
/// The queue has a fixed capacity. Writing never waits: when the queue is full the event is counted and dropped,
/// and a reconciliation scan is requested, because the scan is what recovers anything lost here.
/// </summary>
public sealed class RawEventQueue
{
    private readonly Channel<FileSystemEvent> _channel;
    private readonly ReconciliationTrigger _trigger;
    private long _droppedCount;

    public RawEventQueue(FileGuardSettings settings, ReconciliationTrigger trigger)
    {
        _trigger = trigger;
        _channel = Channel.CreateBounded<FileSystemEvent>(new BoundedChannelOptions(settings.Pipeline.RawEventQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
    }

    /// <summary>
    /// The side that EventDispatcher reads from.
    /// </summary>
    public ChannelReader<FileSystemEvent> Reader => _channel.Reader;

    /// <summary>
    /// How many events were dropped because the queue was full. Each drop is visible here, so loss is never silent.
    /// </summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    /// <summary>
    /// Adds an event without ever waiting. Returns false (after counting the drop and requesting a scan) when the queue is full.
    /// </summary>
    public bool TryWrite(FileSystemEvent fileSystemEvent)
    {
        if (_channel.Writer.TryWrite(fileSystemEvent))
        {
            return true;
        }

        Interlocked.Increment(ref _droppedCount);
        _trigger.Request(ScanReasons.EventQueueFull);
        return false;
    }
}
