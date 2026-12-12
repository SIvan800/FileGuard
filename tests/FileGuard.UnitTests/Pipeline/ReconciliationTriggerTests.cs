using FileGuard.Core.Pipeline;
using FileGuard.UnitTests.Fakes;

namespace FileGuard.UnitTests.Pipeline;

public class ReconciliationTriggerTests
{
    [Fact]
    public async Task OneRequest_WakesTheWaiterWithItsReason()
    {
        var trigger = new ReconciliationTrigger();

        trigger.Request(ScanReasons.Startup);

        Assert.Equal(ScanReasons.Startup, await trigger.WaitAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WaiterThatWasWaitingFirst_IsWokenByALaterRequest()
    {
        var trigger = new ReconciliationTrigger();
        var waiting = trigger.WaitAsync(CancellationToken.None).AsTask();
        await Wait.AssertStillWaitingAsync(waiting);

        trigger.Request(ScanReasons.WatcherOverflow);

        Assert.Equal(ScanReasons.WatcherOverflow, await waiting.WaitAsync(Wait.Limit));
    }

    [Fact]
    public async Task TwoRequests_GiveOneWakeUp_WithBothReasons()
    {
        var trigger = new ReconciliationTrigger();

        trigger.Request(ScanReasons.Periodic);
        trigger.Request(ScanReasons.EventQueueFull);

        Assert.Equal(ScanReasons.Periodic | ScanReasons.EventQueueFull, await trigger.WaitAsync(CancellationToken.None));
        await Wait.AssertStillWaitingAsync(trigger.WaitAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RequestMadeWhileAScanRuns_GivesASecondWakeUp()
    {
        var trigger = new ReconciliationTrigger();
        trigger.Request(ScanReasons.Periodic);
        await trigger.WaitAsync(CancellationToken.None); // the scan starts here...

        trigger.Request(ScanReasons.WatcherOverflow);     // ...and a request arrives during it

        Assert.Equal(ScanReasons.WatcherOverflow, await trigger.WaitAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FullRehashReason_SurvivesMergingInEitherOrder(bool fullRehashFirst)
    {
        var trigger = new ReconciliationTrigger();

        if (fullRehashFirst)
        {
            trigger.Request(ScanReasons.PeriodicFullRehash);
            trigger.Request(ScanReasons.Periodic);
        }
        else
        {
            trigger.Request(ScanReasons.Periodic);
            trigger.Request(ScanReasons.PeriodicFullRehash);
        }

        var reasons = await trigger.WaitAsync(CancellationToken.None);

        Assert.True(reasons.HasFlag(ScanReasons.PeriodicFullRehash));
    }

    [Fact]
    public async Task CancelledWait_Throws()
    {
        var trigger = new ReconciliationTrigger();
        using var cancellation = new CancellationTokenSource();
        var waiting = trigger.WaitAsync(cancellation.Token).AsTask();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
