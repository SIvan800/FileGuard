namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning of the file activity monitor (the "FileActivity" section of appsettings.json): the list of time windows and,
/// for each, how many different files may be touched in it before FileGuard raises a signal.
/// The shipped numbers are placeholders. What counts as abnormal depends on how the monitored directories are normally used,
/// so the right values should be set from measurements: run FileGuard with the monitor's debug logging on during normal work
/// (see FileActivityMonitor) and choose thresholds comfortably above the peaks that normal use produces.
/// </summary>
public class FileActivitySettings
{
    /// <summary>
    /// The rules as written in appsettings.json. It stays null when the file has no rules, so that the built-in defaults can be used;
    /// a list that already contained the defaults would get the file's rules added to it instead of replaced by them.
    /// </summary>
    public List<FileActivityRule>? Rules { get; set; }

    /// <summary>
    /// The rules FileGuard uses: the ones from appsettings.json, or the built-in defaults when there are none.
    /// </summary>
    public IReadOnlyList<FileActivityRule> EffectiveRules => Rules ?? DefaultRules();

    /// <summary>
    /// Two windows: a short one for fast bursts and a long one for slow activity. The thresholds are placeholders (see the class notes).
    /// </summary>
    public static List<FileActivityRule> DefaultRules() =>
    [
        new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 50 },
        new FileActivityRule { Window = TimeSpan.FromMinutes(5), Threshold = 150 },
    ];
}
