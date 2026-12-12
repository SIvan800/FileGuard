namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning knobs of the live monitoring pipeline (the "Pipeline" section of appsettings.json):
/// how many file system events may wait in the first queue, how often and how patiently a locked file is retried,
/// and how soon a failed watcher is restarted. The defaults suit normal use; they are settings mainly so that tests and demos
/// can use very short delays.
/// </summary>
public class PipelineSettings
{
    /// <summary>
    /// How many file system events may wait for processing. When the queue is full further events are counted and dropped,
    /// and a reconciliation scan is requested to recover whatever was lost.
    /// </summary>
    public int RawEventQueueCapacity { get; set; } = 10_000;

    /// <summary>
    /// How many times a file that is locked (or still being written) is read before FileGuard gives up on it until the next scan.
    /// </summary>
    public int MaxReadAttempts { get; set; } = 5;

    /// <summary>
    /// The wait before the first retry. Each following retry waits twice as long as the one before, up to MaxRetryDelay.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest wait between two retries.
    /// </summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long to wait before trying to restart a file system watcher that stopped working
    /// (for example because its directory was deleted or its drive disappeared).
    /// </summary>
    public TimeSpan WatcherRestartDelay { get; set; } = TimeSpan.FromSeconds(10);
}
