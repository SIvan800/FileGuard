namespace FileGuard.Core.Settings;

/// <summary>
/// One rule of the file activity monitor: "if this many different files are touched within this much time, raise a signal".
/// FileActivityMonitor keeps one sliding window per rule, so the rules are what define the time windows.
/// </summary>
public class FileActivityRule
{
    /// <summary>
    /// How far back the window looks. A short window catches bursts, a long window catches slow activity.
    /// </summary>
    public TimeSpan Window { get; set; }

    /// <summary>
    /// The number of different files that must be touched within the window to raise a signal (reaching the number is enough).
    /// </summary>
    public int Threshold { get; set; }

    /// <summary>
    /// Writes a window length the way people say it: "10 s", "5 min".
    /// </summary>
    public static string DescribeWindow(TimeSpan window) =>
        window.TotalSeconds >= 60 && window.TotalSeconds % 60 == 0
            ? $"{window.TotalMinutes:0} min"
            : $"{window.TotalSeconds:0.##} s";
}
