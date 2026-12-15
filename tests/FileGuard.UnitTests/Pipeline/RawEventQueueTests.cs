using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;

namespace FileGuard.UnitTests.Pipeline;

public class RawEventQueueTests
{
    private static FileSystemEvent Event(string path) =>
        new(FileSystemEventType.Changed, path, null, DateTimeOffset.UnixEpoch);

    private static RawEventQueue QueueWithCapacity(int capacity, ReconciliationTrigger trigger) =>
        new(new FileGuardSettings { Pipeline = new PipelineSettings { RawEventQueueCapacity = capacity } }, trigger);

    [Fact]
    public void WrittenEvents_CanBeReadInOrder()
    {
        var queue = QueueWithCapacity(10, new ReconciliationTrigger());

        Assert.True(queue.TryWrite(Event("a")));
        Assert.True(queue.TryWrite(Event("b")));

        Assert.True(queue.Reader.TryRead(out var first));
        Assert.True(queue.Reader.TryRead(out var second));
        Assert.Equal(["a", "b"], [first!.Path, second!.Path]);
        Assert.Equal(0, queue.DroppedCount);
    }

    [Fact]
    public async Task FullQueue_RefusesTheEvent_CountsIt_AndRequestsAScan()
    {
        var trigger = new ReconciliationTrigger();
        var queue = QueueWithCapacity(2, trigger);
        queue.TryWrite(Event("a"));
        queue.TryWrite(Event("b"));

        var accepted = queue.TryWrite(Event("c"));

        Assert.False(accepted);
        Assert.Equal(1, queue.DroppedCount);
        Assert.Equal(ScanReasons.EventQueueFull, await trigger.WaitAsync(CancellationToken.None));
    }

    [Fact]
    public void EveryDroppedEvent_IsCounted()
    {
        var queue = QueueWithCapacity(1, new ReconciliationTrigger());
        queue.TryWrite(Event("a"));

        queue.TryWrite(Event("b"));
        queue.TryWrite(Event("c"));
        queue.TryWrite(Event("d"));

        Assert.Equal(3, queue.DroppedCount);
    }
}
