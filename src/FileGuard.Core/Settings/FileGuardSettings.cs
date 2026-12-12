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
}
