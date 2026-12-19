namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning of the canary files (the "Canary" section of appsettings.json): the file names of the decoys that FileGuard plants in the
/// top level of every monitored directory. There is one canary per name in every directory, so the number of canary files is the
/// number of names times the number of monitored directories (by default two per directory, so at most ten).
/// There is no switch to turn canaries off: they are one of the signals the risk score relies on, and the user is not asked to create them.
/// The default names look like ordinary notes files on purpose. A name such as "fileguard-canary.txt" would tell a careful attacker, or
/// ransomware that skips the files of security tools, exactly which files to leave alone; the file's own text says what it is instead.
/// </summary>
public class CanarySettings
{
    /// <summary>
    /// The names as written in appsettings.json. It stays null when the file has none, so that the built-in names can be used;
    /// a list that already contained the defaults would get the file's names added to it instead of replaced by them.
    /// </summary>
    public List<string>? FileNames { get; set; }

    /// <summary>
    /// The names FileGuard uses: the ones from appsettings.json, or the built-in defaults when there are none.
    /// </summary>
    public IReadOnlyList<string> EffectiveFileNames => FileNames ?? DefaultFileNames();

    /// <summary>
    /// Two plain-looking names that read like ordinary notes files.
    /// </summary>
    public static List<string> DefaultFileNames() => ["Important-Notes.txt", "Meeting-Notes.txt"];
}
