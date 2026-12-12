using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.IntegrationTests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileGuard.IntegrationTests.Infrastructure;

/// <summary>
/// Tests of the real file system watcher against real temporary directories. The operating system may report one change several times
/// and may combine or reorder them, so the tests check that an expected event eventually appears, never exact counts or order.
/// </summary>
public sealed class WatcherSourceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ReconciliationTrigger _trigger = new();
    private readonly FileGuardSettings _settings = new()
    {
        Pipeline = new PipelineSettings { WatcherRestartDelay = TimeSpan.FromMilliseconds(200) },
    };

    private readonly RawEventQueue _events;
    private readonly WatcherSource _source;
    private readonly List<FileSystemEvent> _seen = [];

    public WatcherSourceTests()
    {
        _events = new RawEventQueue(_settings, _trigger);
        _source = new WatcherSource(_events, _trigger, _settings, TimeProvider.System, NullLogger<WatcherSource>.Instance);
    }

    public void Dispose()
    {
        _source.Dispose();
        _temp.Dispose();
    }

    private bool Saw(FileSystemEventKind kind, string path)
    {
        while (_events.Reader.TryRead(out var fileSystemEvent))
        {
            _seen.Add(fileSystemEvent);
        }

        return _seen.Any(e => e.Kind == kind && string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NewFile_IsReported()
    {
        var directory = _temp.CreateDirectory("monitored");
        _source.Start([directory]);

        var file = _temp.CreateFile(@"monitored\new.txt");

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, file), "a Created event for the new file");
    }

    [Fact]
    public async Task ChangedFile_IsReported()
    {
        var file = _temp.CreateFile(@"monitored\a.txt", "one");
        _source.Start([_temp.Combine("monitored")]);

        await File.WriteAllTextAsync(file, "two, longer");

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Changed, file), "a Changed event for the file");
    }

    [Fact]
    public async Task DeletedFile_IsReported()
    {
        var file = _temp.CreateFile(@"monitored\a.txt");
        _source.Start([_temp.Combine("monitored")]);

        File.Delete(file);

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Deleted, file), "a Deleted event for the file");
    }

    [Fact]
    public async Task RenamedFile_IsReported_WithItsOldPath()
    {
        var oldPath = _temp.CreateFile(@"monitored\old.txt");
        var newPath = _temp.Combine(@"monitored\new.txt");
        _source.Start([_temp.Combine("monitored")]);

        File.Move(oldPath, newPath);

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Renamed, newPath), "a Renamed event");
        Assert.Contains(_seen, e => e.Kind == FileSystemEventKind.Renamed
            && string.Equals(e.OldPath, oldPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FileInASubdirectory_IsReported()
    {
        _temp.CreateDirectory(@"monitored\deep\deeper");
        _source.Start([_temp.Combine("monitored")]);

        var file = _temp.CreateFile(@"monitored\deep\deeper\a.txt");

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, file), "a Created event from a subdirectory");
    }

    [Fact]
    public async Task EventPaths_AreNormalised_SoTheyMatchTheFileLister()
    {
        var directory = _temp.CreateDirectory("monitored");
        var awkwardSpelling = Path.Combine(directory, "..", "monitored"); // the same directory, spelled with ".."
        _source.Start([awkwardSpelling]);

        var file = _temp.CreateFile(@"monitored\a.txt");

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, file), "a Created event whose path has no double dots in it");
    }

    [Fact]
    public async Task EveryMonitoredDirectory_IsWatched()
    {
        var first = _temp.CreateDirectory("first");
        var second = _temp.CreateDirectory("second");
        _source.Start([first, second]);

        var inFirst = _temp.CreateFile(@"first\a.txt");
        var inSecond = _temp.CreateFile(@"second\b.txt");

        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, inFirst), "an event from the first directory");
        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, inSecond), "an event from the second directory");
    }

    [Fact]
    public async Task Events_CarryTheTimeTheyWereSeen()
    {
        var directory = _temp.CreateDirectory("monitored");
        _source.Start([directory]);
        var before = DateTimeOffset.UtcNow;

        var file = _temp.CreateFile(@"monitored\a.txt");
        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, file), "a Created event");

        var created = _seen.First(e => e.Kind == FileSystemEventKind.Created);
        Assert.InRange(created.Timestamp, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task AfterDispose_NothingIsReported()
    {
        var directory = _temp.CreateDirectory("monitored");
        _source.Start([directory]);
        _source.Dispose();

        _temp.CreateFile(@"monitored\late.txt");

        await Eventually.StaysFalseAsync(() => _events.Reader.TryRead(out _), TimeSpan.FromMilliseconds(500), "no events after the source was disposed");
    }

    [Fact]
    public async Task DirectoryThatDoesNotExistYet_IsWatchedOnceItAppears_AndAScanIsRequested()
    {
        var missing = _temp.Combine("later");
        _source.Start([missing]);

        Directory.CreateDirectory(missing);

        var reasons = await _trigger.WaitAsync(CancellationToken.None).AsTask().WaitAsync(Eventually.Limit);
        Assert.Equal(ScanReasons.WatcherRestarted, reasons);

        var file = _temp.CreateFile(@"later\a.txt");
        await Eventually.TrueAsync(() => Saw(FileSystemEventKind.Created, file), "events from the directory once it exists");
    }
}
