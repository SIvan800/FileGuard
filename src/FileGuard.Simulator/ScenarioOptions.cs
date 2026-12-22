namespace FileGuard.Simulator;

/// <summary>
/// How a scenario in <see cref="PartialEncryptionScenario"/> chooses the bytes it overwrites: the first part of the file, or blocks spread
/// evenly through the whole file.
/// </summary>
public enum PartialMode
{
    Head,
    Intermittent,
}

/// <summary>
/// The settings a user can give a scenario. Everything is optional: a value that is not set is replaced by the scenario's own default,
/// because a good default differs by scenario (the slow one waits half a minute between files, the fast ones do not wait at all).
/// </summary>
public sealed record ScenarioOptions
{
    /// <summary>
    /// How many files the scenario works on.
    /// </summary>
    public int? Files { get; init; }

    /// <summary>
    /// Which types of file the scenario works on; all of them by default. The number in <see cref="Files"/> is applied after this selection,
    /// so "pdf" with 60 files means the first 60 PDFs.
    /// </summary>
    public TestFileType Types { get; init; } = TestFileType.All;

    /// <summary>
    /// The time the scenario waits after each file.
    /// </summary>
    public TimeSpan? Delay { get; init; }

    /// <summary>
    /// For partial encryption: the share of each file that is overwritten, from 0 to 1.
    /// </summary>
    public double? Portion { get; init; }

    /// <summary>
    /// For partial encryption: which bytes are overwritten.
    /// </summary>
    public PartialMode? Mode { get; init; }

    /// <summary>
    /// The suffix (with its dot) that is added to each file name. For the encryption scenarios, no suffix means the files keep their names.
    /// </summary>
    public string? Suffix { get; init; }

    /// <summary>
    /// Also leave a ransom-note-like file (HOW_TO_DECRYPT.txt, which says plainly that it is a simulation) in each directory that is attacked.
    /// </summary>
    public bool DropNote { get; init; }

    /// <summary>
    /// Also attack FileGuard's canary files, which the simulator did not create. They are attacked first, and only those exact names are touched.
    /// </summary>
    public bool HitCanaries { get; init; }

    /// <summary>
    /// The names of the canary files, as in FileGuard's Canary:FileNames setting.
    /// </summary>
    public IReadOnlyList<string> CanaryNames { get; init; } = ["Important-Notes.txt", "Meeting-Notes.txt"];
}
