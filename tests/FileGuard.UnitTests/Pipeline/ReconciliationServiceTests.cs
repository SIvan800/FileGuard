using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static FileGuard.UnitTests.Fakes.TestData;

namespace FileGuard.UnitTests.Pipeline;

public class ReconciliationServiceTests
{
    private const string Doc = @"C:\Docs\report.docx";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly InMemoryFileEnumerator _enumerator = new();
    private readonly ChangeTracker _tracker = new();
    private readonly ReconciliationTrigger _trigger = new();
    private readonly ListLogger<ReconciliationService> _logger = new();
    private readonly FileGuardSettings _settings = new()
    {
        MonitoredDirectories = [@"C:\Docs"],
        Reconciliation = new ReconciliationSettings
        {
            FullRehashOnStartup = true,
            MetadataScanInterval = TimeSpan.FromMinutes(5),
            FullRehashInterval = TimeSpan.FromHours(6),
            MinimumGapBetweenScans = TimeSpan.FromSeconds(10),
        },
    };

    private readonly AnalysisQueue _queue;

    public ReconciliationServiceTests()
    {
        _queue = new AnalysisQueue(_time);
        _tracker.Load(BaselineOf(Entry(Doc, "AAA")));
        _enumerator.Result = new FileScanResult([new FileMetadata(Doc, 10, Time1)], []);
    }

    private ReconciliationService Service(IFileEnumerator? enumerator = null) => new(
        enumerator ?? _enumerator, _tracker, _queue, _trigger,
        new RawEventQueue(_settings, _trigger), _settings, _time, _logger);

    private async Task<AnalysisRequest> NextAsync() => await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit);

    // The service starts its pause between scans on its own thread, so the test cannot know the exact moment the pause begins.
    // Advancing the fake clock until the awaited work appears is correct whether the advance comes before or after that moment.
    private async Task<AnalysisRequest> NextAfterAdvancingAsync(Task<AnalysisRequest> next, TimeSpan step)
    {
        var deadline = DateTime.UtcNow + Wait.Limit;
        while (!next.IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The expected scan did not happen.");
            }

            _time.Advance(step);
            await Task.Delay(20);
        }

        return await next;
    }

    [Fact]
    public async Task CheapScan_QueuesOnlyWhatLooksDifferent_InTheScanLane()
    {
        _enumerator.Result = new FileScanResult(
            [new FileMetadata(Doc, 10, Time1), new FileMetadata(@"C:\Docs\new.txt", 5, Time1)], []);

        var queued = await Service().ScanOnceAsync(fullRehash: false);

        Assert.Equal(1, queued);
        var request = await NextAsync();
        Assert.Equal(@"C:\Docs\new.txt", request.Path);
        Assert.Equal(AnalysisSource.Scan, request.Source);
    }

    [Fact]
    public async Task CheapScan_QueuesAFileThatDisappeared()
    {
        _enumerator.Result = new FileScanResult([], []);

        await Service().ScanOnceAsync(fullRehash: false);

        Assert.Equal(Doc, (await NextAsync()).Path);
    }

    [Fact]
    public async Task FullRehash_QueuesEveryFile_EvenWhenNothingLooksDifferent()
    {
        var queued = await Service().ScanOnceAsync(fullRehash: true);

        Assert.Equal(1, queued);
    }

    [Fact]
    public async Task ScanUsesTheConfiguredDirectories()
    {
        await Service().ScanOnceAsync(fullRehash: false);

        Assert.Equal([@"C:\Docs"], _enumerator.ScannedDirectories);
    }

    [Fact]
    public async Task DirectoryThatCouldNotBeListed_IsWarnedAbout()
    {
        _enumerator.Result = new FileScanResult([], [new UnreadableDirectory(@"C:\Docs\Secret", "Access denied")]);

        await Service().ScanOnceAsync(fullRehash: false);

        Assert.Contains(_logger.Messages, m => m.StartsWith("Warning") && m.Contains(@"C:\Docs\Secret"));
    }

    [Fact]
    public async Task StartupRequest_RunsAFullScan()
    {
        using var cancellation = new CancellationTokenSource();
        var running = Service().RunAsync(cancellation.Token);

        _trigger.Request(ScanReasons.Startup);

        Assert.Equal(Doc, (await NextAsync()).Path); // a cheap scan would have found nothing to queue
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
        Assert.Contains(_logger.Messages, m => m.Contains("all files re-read") && m.Contains("Startup"));
    }

    [Fact]
    public async Task StartupRequest_RunsACheapScan_WhenFullRehashOnStartupIsOff()
    {
        _settings.Reconciliation.FullRehashOnStartup = false;
        using var cancellation = new CancellationTokenSource();
        var running = Service().RunAsync(cancellation.Token);

        _trigger.Request(ScanReasons.Startup);

        await Wait.UntilAsync(() => _logger.Messages.Any(m => m.Contains("Scan finished")));
        Assert.Equal(0, _queue.PendingCount);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
    }

    [Fact]
    public async Task Timer_RequestsACheapScanAtEveryInterval()
    {
        _enumerator.Result = new FileScanResult([new FileMetadata(Doc, 999, Time1)], []); // the size differs
        using var cancellation = new CancellationTokenSource();
        var running = Service().RunAsync(cancellation.Token);

        _time.Advance(_settings.Reconciliation.MetadataScanInterval);

        Assert.Equal(Doc, (await NextAsync()).Path);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
        Assert.Contains(_logger.Messages, m => m.Contains("sizes and times only") && m.Contains("Periodic"));
    }

    [Fact]
    public async Task Timer_RequestsAFullRehashOnceTheFullRehashIntervalHasPassed()
    {
        using var cancellation = new CancellationTokenSource();
        var running = Service().RunAsync(cancellation.Token);

        _time.Advance(_settings.Reconciliation.FullRehashInterval);

        Assert.Equal(Doc, (await NextAsync()).Path); // nothing looks different, so only a full rehash queues the file
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
        Assert.Contains(_logger.Messages, m => m.Contains("all files re-read") && m.Contains("PeriodicFullRehash"));
    }

    [Fact]
    public async Task FailedScan_IsRepeated_AsTheSameTypeOfScan_AfterTheMinimumGap()
    {
        var flaky = new FlakyEnumerator(_enumerator);
        using var cancellation = new CancellationTokenSource();
        var running = Service(flaky).RunAsync(cancellation.Token);

        _trigger.Request(ScanReasons.Startup);
        await Wait.UntilAsync(() => flaky.Calls == 1);
        await Wait.UntilAsync(() => _logger.Messages.Any(m => m.StartsWith("Error")));

        var next = _queue.DequeueAsync(CancellationToken.None).AsTask();
        var request = await NextAfterAdvancingAsync(next, _settings.Reconciliation.MinimumGapBetweenScans);

        Assert.Equal(Doc, request.Path);
        Assert.Equal(2, flaky.Calls);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
    }

    [Fact]
    public async Task ScansAreSeparatedByTheMinimumGap()
    {
        _enumerator.Result = new FileScanResult([new FileMetadata(Doc, 999, Time1)], []); // looks different on every cheap scan
        using var cancellation = new CancellationTokenSource();
        var running = Service().RunAsync(cancellation.Token);

        _trigger.Request(ScanReasons.WatcherOverflow);
        await NextAsync();
        _trigger.Request(ScanReasons.WatcherOverflow);

        var next = _queue.DequeueAsync(CancellationToken.None).AsTask();
        await Wait.AssertStillWaitingAsync(next); // held back by the gap
        var request = await NextAfterAdvancingAsync(next, _settings.Reconciliation.MinimumGapBetweenScans);

        Assert.Equal(Doc, request.Path);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
    }

    private sealed class FlakyEnumerator(IFileEnumerator inner) : IFileEnumerator
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public FileScanResult Enumerate(IReadOnlyList<string> directories) =>
            Interlocked.Increment(ref _calls) == 1 ? throw new IOException("disk hiccup") : inner.Enumerate(directories);
    }
}
