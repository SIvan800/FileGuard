using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Infrastructure.FileSystem;

/// <summary>
/// The ears of FileGuard: the only component that talks to the operating system's change notifications.
/// It keeps one FileSystemWatcher per monitored directory (subdirectories included) and does nothing but translate each notification
/// into a FileSystemEvent, stamp it with the time and put it on RawEventQueue. It does no file access and no analysis,
/// because the operating system calls it on its own threads and loses events if it is slow.
/// It also handles the watcher's own failures. When the watcher's buffer overflows, events were lost, so it requests a reconciliation scan.
/// When a watcher stops working (its directory was deleted, its drive disappeared) it tries to start it again at a regular interval,
/// and requests a scan once it is back, because events were missed in between.
/// </summary>
public sealed class WatcherSource(
    RawEventQueue queue,
    ReconciliationTrigger trigger,
    FileGuardSettings settings,
    TimeProvider timeProvider,
    ILogger<WatcherSource> logger) : IDisposable
{
    // The largest buffer Windows allows (64 KB). A bigger buffer means fewer overflows during a burst of changes.
    private const int WatcherBufferSize = 64 * 1024;

    private sealed class Watched(string directory)
    {
        public string Directory { get; } = directory;

        public FileSystemWatcher? Watcher { get; set; }

        public bool Restarting { get; set; }
    }

    private readonly object _gate = new();
    private readonly List<Watched> _watched = [];
    private readonly CancellationTokenSource _stopping = new();
    private bool _disposed;

    /// <summary>
    /// Starts watching the given directories. A directory that cannot be watched right now is retried in the background.
    /// </summary>
    public void Start(IEnumerable<string> directories)
    {
        lock (_gate)
        {
            foreach (var directory in directories)
            {
                var watched = new Watched(directory);
                _watched.Add(watched);

                try
                {
                    Create(watched);
                    logger.LogInformation("Watching {Directory}", directory);
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Could not start watching {Directory}; will retry.", directory);
                    BeginRestart(watched);
                }
            }
        }
    }

    /// <summary>
    /// Stops all watchers and cancels pending restarts.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopping.Cancel();

            foreach (var watched in _watched)
            {
                watched.Watcher?.Dispose();
                watched.Watcher = null;
            }
        }

        _stopping.Dispose();
    }

    private void Create(Watched watched)
    {
        // The same normalised form of the path that FileEnumerator uses (for example a short 8.3 name or "..\" is resolved),
        // so the watcher and the scans always spell a file's path the same way and ChangeTracker recognises it.
        var watcher = new FileSystemWatcher(Path.GetFullPath(watched.Directory))
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = WatcherBufferSize,
        };

        watcher.Created += (_, e) => Publish(FileSystemEventKind.Created, e.FullPath, null);
        watcher.Changed += (_, e) => Publish(FileSystemEventKind.Changed, e.FullPath, null);
        watcher.Deleted += (_, e) => Publish(FileSystemEventKind.Deleted, e.FullPath, null);
        watcher.Renamed += (_, e) => Publish(FileSystemEventKind.Renamed, e.FullPath, e.OldFullPath);
        watcher.Error += (_, e) => OnError(watched, e.GetException());

        watcher.EnableRaisingEvents = true;
        watched.Watcher = watcher;
    }

    // Runs on the operating system's thread: translate, enqueue, return. An exception here could crash the whole process.
    private void Publish(FileSystemEventKind kind, string path, string? oldPath)
    {
        try
        {
            queue.TryWrite(new FileSystemEvent(kind, path, oldPath, timeProvider.GetUtcNow()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not queue a file system event for {Path}", path);
        }
    }

    private void OnError(Watched watched, Exception exception)
    {
        if (exception is InternalBufferOverflowException)
        {
            logger.LogWarning("The watcher for {Directory} overflowed; some events were lost. A scan will recover them.", watched.Directory);
            trigger.Request(ScanReasons.WatcherOverflow);
            return;
        }

        logger.LogWarning(exception, "The watcher for {Directory} stopped working; it will be restarted.", watched.Directory);

        lock (_gate)
        {
            BeginRestart(watched);
        }
    }

    // Must be called with the lock held.
    private void BeginRestart(Watched watched)
    {
        if (_disposed || watched.Restarting)
        {
            return;
        }

        watched.Restarting = true;
        watched.Watcher?.Dispose();
        watched.Watcher = null;

        _ = RestartLoopAsync(watched, _stopping.Token);
    }

    private async Task RestartLoopAsync(Watched watched, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(settings.Pipeline.WatcherRestartDelay, timeProvider, cancellationToken);

                try
                {
                    lock (_gate)
                    {
                        if (_disposed)
                        {
                            return;
                        }

                        Create(watched);
                        watched.Restarting = false;
                    }

                    logger.LogInformation("Watching {Directory} again.", watched.Directory);
                    trigger.Request(ScanReasons.WatcherRestarted);
                    return;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Still cannot watch {Directory}: {Reason}", watched.Directory, ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
    }
}
