namespace FileGuard.Core.Settings;

/// <summary>
/// The user's configuration, as written in the "FileGuard" section of appsettings.json.
/// It is loaded once at startup and handed to every component that needs it, so none of them
/// has to know how or where the settings were read from.
/// </summary>
public class FileGuardSettings
{
    /// <summary>
    /// Full paths of the directories to monitor (up to 5 directories).
    /// </summary>
    public List<string> MonitoredDirectories { get; set; } = [];

    /// <summary>
    /// The directory where baseline.json will be stored. It must be outside the monitored directories.
    /// When it is left empty, %LOCALAPPDATA%\FileGuard is used.
    /// </summary>
    public string BaselineDirectory { get; set; } = "";

    /// <summary>
    /// The tuning of the live monitoring pipeline: queue size, retries of locked files, watcher restarts.
    /// </summary>
    public PipelineSettings Pipeline { get; set; } = new();

    /// <summary>
    /// The schedule of the periodic scans that catch what the watcher missed.
    /// </summary>
    public ReconciliationSettings Reconciliation { get; set; } = new();

    /// <summary>
    /// The time windows and limits of the file activity monitor, which watches for an abnormal rate of file activity.
    /// </summary>
    public FileActivitySettings FileActivity { get; set; } = new();

    /// <summary>
    /// The tuning of the file-characteristics detectors: the entropy increase, the suspicious suffixes and the ransom-note name patterns.
    /// </summary>
    public DetectionSettings Detection { get; set; } = new();

    /// <summary>
    /// The file names of the canary (decoy) files that FileGuard places in every monitored directory.
    /// </summary>
    public CanarySettings Canary { get; set; } = new();

    /// <summary>
    /// The tuning of the risk score: the evidence window and the amount of evidence that makes each type significant.
    /// </summary>
    public RiskSettings Risk { get; set; } = new();
}
