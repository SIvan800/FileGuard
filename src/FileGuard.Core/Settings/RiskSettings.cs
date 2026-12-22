namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning of the risk score (the "Risk" section of appsettings.json): how far back evidence counts, how many points each type of
/// evidence is worth, how many files are needed before entropy and suffix evidence earns its full points (by default one: every type of
/// evidence earns its whole weight as soon as it appears, even on a single file), and the scores at which the severities start.
/// EVERY NUMBER HERE IS A FILEGUARD PLACEHOLDER, NOT A RESEARCH-BACKED VALUE. A review of the published detectors (CryptoDrop, Redemption,
/// ShieldFS, a honeypot study by Moore, and others) found no weights or thresholds that transfer to a global, file-based score, and no source
/// for a time window of this kind. The values are meant to be tuned later, on measurements of ordinary workloads and of simulated attacks.
/// Unless the user raises the number of files for entropy or suffix, every type of evidence earns its full points as soon as it is present.
/// </summary>
public class RiskSettings
{
    /// <summary>
    /// How far back evidence counts. Signals older than this (measured from the newest signal) are forgotten, and when no signal arrives for
    /// this long a new incident starts with the next one. Placeholder: 5 minutes, the same as the long file-activity window.
    /// </summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The points each type of evidence is worth.
    /// </summary>
    public RiskWeights Weights { get; set; } = new();

    /// <summary>
    /// How many different files with an entropy increase earn the full entropy weight; fewer earn a proportional share.
    /// The default is 1: an entropy increase on a single file earns the whole weight. Raise it to ask for more files before the whole
    /// weight is earned (one file with a higher entropy can be a harmless compressed save).
    /// </summary>
    public int EntropyIncreaseFilesForFullWeight { get; set; } = 1;

    /// <summary>
    /// How many different files with a suspicious suffix earn the full suffix weight. The default is 1, as for entropy.
    /// </summary>
    public int SuspiciousSuffixFilesForFullWeight { get; set; } = 1;

    /// <summary>
    /// The scores at which Info, Warning and Critical start.
    /// </summary>
    public RiskThresholds Thresholds { get; set; } = new();

    /// <summary>
    /// How many affected files the console alert lists before it says "and N more". The alert log always lists all of them.
    /// </summary>
    public int ConsoleFilesShown { get; set; } = 10;
}
