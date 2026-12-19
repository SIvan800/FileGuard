using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileGuard.UnitTests.Pipeline;

public class EventDispatcherTests
{
    private readonly RawEventQueue _events;
    private readonly AnalysisQueue _analysis = new(TimeProvider.System);
    private readonly SignalQueue _signals = new();
    private readonly ListLogger<EventDispatcher> _logger = new();
    private readonly EventDispatcher _dispatcher;

    public EventDispatcherTests()
    {
        var settings = new FileGuardSettings
        {
            FileActivity = new FileActivitySettings { Rules = [new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 3 }] },
        };

        _events = new RawEventQueue(settings, new ReconciliationTrigger());
        _dispatcher = new EventDispatcher(_events, _analysis, new FileActivityMonitor(settings, NullLogger<FileActivityMonitor>.Instance), _signals, _logger);
    }

    private static FileSystemEvent Event(FileSystemEventType type, string path, string? oldPath = null) =>
        new(type, path, oldPath, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(FileSystemEventType.Created)]
    [InlineData(FileSystemEventType.Changed)]
    [InlineData(FileSystemEventType.Deleted)]
    public async Task OrdinaryEvent_BecomesALiveRequestForThePath(FileSystemEventType type)
    {
        _dispatcher.Dispatch(Event(type, @"C:\Docs\a.txt"));

        var request = await _analysis.DequeueAsync(CancellationToken.None);
        Assert.Equal(new AnalysisRequest(@"C:\Docs\a.txt", null, AnalysisSource.Live), request);
    }

    [Fact]
    public async Task Rename_CarriesTheOldPath()
    {
        _dispatcher.Dispatch(Event(FileSystemEventType.Renamed, @"C:\Docs\new.txt", @"C:\Docs\old.txt"));

        var request = await _analysis.DequeueAsync(CancellationToken.None);
        Assert.Equal(@"C:\Docs\old.txt", request.OldPath);
    }

    [Fact]
    public async Task ManyEventsForOneFile_BecomeOneRequest()
    {
        for (var i = 0; i < 20; i++)
        {
            _dispatcher.Dispatch(Event(FileSystemEventType.Changed, @"C:\Docs\a.txt"));
        }

        Assert.Equal(1, _analysis.PendingCount);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RunningLoop_MovesEventsFromTheFirstQueueToTheSecond()
    {
        using var cancellation = new CancellationTokenSource();
        var running = _dispatcher.RunAsync(cancellation.Token);

        _events.TryWrite(Event(FileSystemEventType.Created, @"C:\Docs\a.txt"));
        _events.TryWrite(Event(FileSystemEventType.Created, @"C:\Docs\b.txt"));

        await Wait.UntilAsync(() => _analysis.PendingCount == 2);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit); // stopping is not an error
    }

    [Fact]
    public void EventsAreCountedByTheActivityMonitor_AndASignalIsLoggedAsAWarning()
    {
        _dispatcher.Dispatch(Event(FileSystemEventType.Created, @"C:\Docs\a.txt"));
        _dispatcher.Dispatch(Event(FileSystemEventType.Changed, @"C:\Other\b.txt"));
        Assert.Empty(_logger.Messages);

        _dispatcher.Dispatch(Event(FileSystemEventType.Deleted, @"D:\Third\c.txt"));

        var message = Assert.Single(_logger.Messages);
        Assert.StartsWith("Warning: File activity: 3 files in 10 s (limit 3)", message);
        Assert.Contains("Modified 1, Created 1, Renamed 0, Deleted 1", message);
    }

    [Fact]
    public void ActivitySignal_IsAlsoPassedOnToTheRiskScore()
    {
        _dispatcher.Dispatch(Event(FileSystemEventType.Created, @"C:\Docs\a.txt"));
        _dispatcher.Dispatch(Event(FileSystemEventType.Changed, @"C:\Other\b.txt"));
        Assert.False(_signals.Reader.TryRead(out _)); // below the limit: nothing to pass on

        _dispatcher.Dispatch(Event(FileSystemEventType.Deleted, @"D:\Third\c.txt"));

        Assert.True(_signals.Reader.TryRead(out var item));
        var signal = Assert.IsType<FileActivitySignal>(item);
        Assert.Equal(3, signal.DistinctFiles);
        Assert.False(_signals.Reader.TryRead(out _));
    }

    [Fact]
    public async Task EventsAreStillQueuedForAnalysis_WhenASignalIsRaised()
    {
        for (var i = 0; i < 3; i++)
        {
            _dispatcher.Dispatch(Event(FileSystemEventType.Changed, $@"C:\Docs\{i}.txt"));
        }

        Assert.Equal(3, _analysis.PendingCount);
        await Task.CompletedTask;
    }
}
