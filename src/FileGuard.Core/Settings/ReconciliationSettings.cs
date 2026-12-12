namespace FileGuard.Core.Settings;

/// <summary>
/// The schedule of the reconciliation scans (the "Reconciliation" section of appsettings.json).
/// The file system watcher can miss events (its buffer overflows, a directory is replaced, FileGuard was not running),
/// so FileGuard regularly compares the directories with what it knows. A cheap scan only compares sizes and modification times;
/// a full rehash reads every file and also catches a change that kept the size and the timestamp.
/// </summary>
public class ReconciliationSettings
{
    /// <summary>
    /// Whether the scan at startup reads every file. It catches changes made while FileGuard was not running,
    /// including ones that preserved the size and the timestamp. Live monitoring does not wait for it.
    /// </summary>
    public bool FullRehashOnStartup { get; set; } = true;

    /// <summary>
    /// How often the cheap scan runs. It lists files with their size and modification time and opens nothing.
    /// </summary>
    public TimeSpan MetadataScanInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How often a scan reads every file. It costs disk time proportional to the amount of data, so it is far less frequent.
    /// </summary>
    public TimeSpan FullRehashInterval { get; set; } = TimeSpan.FromHours(6);

    /// <summary>
    /// The shortest pause between two scans, so a storm of watcher errors produces one scan per pause instead of back-to-back scans.
    /// </summary>
    public TimeSpan MinimumGapBetweenScans { get; set; } = TimeSpan.FromSeconds(10);
}
