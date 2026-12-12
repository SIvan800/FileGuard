using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;

namespace FileGuard.UnitTests.Pipeline;

public class EventDispatcherTests
{
    private readonly RawEventQueue _events;
    private readonly AnalysisQueue _analysis = new(TimeProvider.System);
    private readonly EventDispatcher _dispatcher;

    public EventDispatcherTests()
    {
        _events = new RawEventQueue(new FileGuardSettings(), new ReconciliationTrigger());
        _dispatcher = new EventDispatcher(_events, _analysis);
    }

    private static FileSystemEvent Event(FileSystemEventKind kind, string path, string? oldPath = null) =>
        new(kind, path, oldPath, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(FileSystemEventKind.Created)]
    [InlineData(FileSystemEventKind.Changed)]
    [InlineData(FileSystemEventKind.Deleted)]
    public async Task OrdinaryEvent_BecomesALiveRequestForThePath(FileSystemEventKind kind)
    {
        _dispatcher.Dispatch(Event(kind, @"C:\Docs\a.txt"));

        var request = await _analysis.DequeueAsync(CancellationToken.None);
        Assert.Equal(new AnalysisRequest(@"C:\Docs\a.txt", null, AnalysisSource.Live), request);
    }

    [Fact]
    public async Task Rename_CarriesTheOldPath()
    {
        _dispatcher.Dispatch(Event(FileSystemEventKind.Renamed, @"C:\Docs\new.txt", @"C:\Docs\old.txt"));

        var request = await _analysis.DequeueAsync(CancellationToken.None);
        Assert.Equal(@"C:\Docs\old.txt", request.OldPath);
    }

    [Fact]
    public async Task ManyEventsForOneFile_BecomeOneRequest()
    {
        for (var i = 0; i < 20; i++)
        {
            _dispatcher.Dispatch(Event(FileSystemEventKind.Changed, @"C:\Docs\a.txt"));
        }

        Assert.Equal(1, _analysis.PendingCount);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RunningLoop_MovesEventsFromTheFirstQueueToTheSecond()
    {
        using var cancellation = new CancellationTokenSource();
        var running = _dispatcher.RunAsync(cancellation.Token);

        _events.TryWrite(Event(FileSystemEventKind.Created, @"C:\Docs\a.txt"));
        _events.TryWrite(Event(FileSystemEventKind.Created, @"C:\Docs\b.txt"));

        await Wait.UntilAsync(() => _analysis.PendingCount == 2);
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit); // stopping is not an error
    }
}
