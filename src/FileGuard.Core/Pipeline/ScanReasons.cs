namespace FileGuard.Core.Pipeline;

/// <summary>
/// The reasons a reconciliation scan can be requested. Several reasons can be combined into one value,
/// so that requests arriving close together are served by a single scan which still knows everything it was asked for
/// (for example that one of the requests wanted every file re-read).
/// </summary>
[Flags]
public enum ScanReasons
{
    None = 0,

    /// <summary>
    /// FileGuard just started; the files may have changed while it was not running.
    /// </summary>
    Startup = 1,

    /// <summary>
    /// The regular timer for the cheap scan (sizes and modification times only).
    /// </summary>
    Periodic = 2,

    /// <summary>
    /// The regular timer for the thorough scan that reads every file.
    /// </summary>
    PeriodicFullRehash = 4,

    /// <summary>
    /// The watcher's internal buffer overflowed, so some events were lost.
    /// </summary>
    WatcherOverflow = 8,

    /// <summary>
    /// A watcher stopped and was started again, so events may have been missed in between.
    /// </summary>
    WatcherRestarted = 16,

    /// <summary>
    /// The queue of file system events was full, so some events were dropped.
    /// </summary>
    EventQueueFull = 32,

    /// <summary>
    /// A directory was renamed or deleted; the watcher does not report the files inside it.
    /// </summary>
    DirectoryRenamedOrDeleted = 64,

    /// <summary>
    /// The previous scan failed with an error and must be repeated.
    /// </summary>
    PreviousScanFailed = 128,
}
