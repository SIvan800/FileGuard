using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace FileGuard.UnitTests.Pipeline;

public class AnalysisQueueTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly AnalysisQueue _queue;

    public AnalysisQueueTests() => _queue = new AnalysisQueue(_time);

    private static AnalysisRequest Live(string path, string? oldPath = null, int attempt = 0) =>
        new(path, oldPath, AnalysisSource.Live, attempt);

    private static AnalysisRequest Scan(string path) => new(path, null, AnalysisSource.Scan);

    private async Task<AnalysisRequest> NextAsync() => await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit);

    [Fact]
    public async Task RequestsAreServedInTheOrderTheyArrived()
    {
        _queue.Enqueue(Live("a"));
        _queue.Enqueue(Live("b"));

        Assert.Equal("a", (await NextAsync()).Path);
        Assert.Equal("b", (await NextAsync()).Path);
    }

    [Fact]
    public async Task SamePathTwice_IsOneRequest_EvenWithDifferentCase()
    {
        _queue.Enqueue(Live(@"C:\Docs\a.txt"));
        _queue.Enqueue(Live(@"C:\DOCS\A.TXT"));

        Assert.Equal(1, _queue.PendingCount);
        await NextAsync();
        await Wait.AssertStillWaitingAsync(_queue.DequeueAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task MergedRequest_KeepsTheOldPathOfAnEarlierRename()
    {
        _queue.Enqueue(Live("new.txt", oldPath: "old.txt"));
        _queue.Enqueue(Live("new.txt"));

        var request = await NextAsync();

        Assert.Equal("old.txt", request.OldPath);
    }

    [Fact]
    public async Task LiveLane_IsServedBeforeTheScanLane()
    {
        _queue.Enqueue(Scan("from-scan"));
        _queue.Enqueue(Live("from-watcher"));

        Assert.Equal("from-watcher", (await NextAsync()).Path);
        Assert.Equal("from-scan", (await NextAsync()).Path);
    }

    [Fact]
    public async Task SamePathInBothLanes_IsServedTwice()
    {
        _queue.Enqueue(Live("a"));
        _queue.Enqueue(Scan("a"));

        Assert.Equal(AnalysisSource.Live, (await NextAsync()).Source);
        Assert.Equal(AnalysisSource.Scan, (await NextAsync()).Source);
    }

    [Fact]
    public async Task PathTakenByTheAnalyzer_CanBeQueuedAgain()
    {
        _queue.Enqueue(Live("a"));
        await NextAsync();

        _queue.Enqueue(Live("a"));

        Assert.Equal("a", (await NextAsync()).Path);
    }

    [Fact]
    public async Task EmptyQueue_WaitsUntilARequestArrives()
    {
        var waiting = _queue.DequeueAsync(CancellationToken.None).AsTask();
        await Wait.AssertStillWaitingAsync(waiting);

        _queue.Enqueue(Live("a"));

        Assert.Equal("a", (await waiting.WaitAsync(Wait.Limit)).Path);
    }

    [Fact]
    public async Task DelayedRequest_IsHeldBackUntilItsTime()
    {
        _queue.ScheduleRetry(Live("locked.txt", attempt: 1), TimeSpan.FromSeconds(5));
        var waiting = _queue.DequeueAsync(CancellationToken.None).AsTask();

        await Wait.AssertStillWaitingAsync(waiting);
        _time.Advance(TimeSpan.FromSeconds(4));
        await Wait.AssertStillWaitingAsync(waiting);
        _time.Advance(TimeSpan.FromSeconds(1));

        var request = await waiting.WaitAsync(Wait.Limit);
        Assert.Equal("locked.txt", request.Path);
        Assert.Equal(1, request.Attempt);
    }

    [Fact]
    public async Task DelayedRequest_DoesNotBlockOtherRequests()
    {
        _queue.ScheduleRetry(Live("locked.txt", attempt: 1), TimeSpan.FromMinutes(1));
        _queue.Enqueue(Live("other.txt"));

        Assert.Equal("other.txt", (await NextAsync()).Path);
    }

    [Fact]
    public async Task NewEventForADelayedPath_MakesItReadyAtOnce()
    {
        _queue.ScheduleRetry(Live("locked.txt", attempt: 3), TimeSpan.FromMinutes(1));

        _queue.Enqueue(Live("locked.txt"));

        var request = await NextAsync();
        Assert.Equal("locked.txt", request.Path);
        Assert.Equal(0, request.Attempt); // a fresh event starts the attempts over
        Assert.Equal(0, _queue.PendingCount);

        // The old delayed record must not bring the path back later.
        _time.Advance(TimeSpan.FromMinutes(2));
        await Wait.AssertStillWaitingAsync(_queue.DequeueAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RetryForAPathThatWasQueuedMeanwhile_IsIgnored()
    {
        _queue.Enqueue(Live("a"));

        _queue.ScheduleRetry(Live("a", attempt: 2), TimeSpan.FromSeconds(1));

        Assert.Equal(1, _queue.PendingCount);
        Assert.Equal(0, (await NextAsync()).Attempt);
    }

    [Fact]
    public async Task CancelledWait_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        var waiting = _queue.DequeueAsync(cancellation.Token).AsTask();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
