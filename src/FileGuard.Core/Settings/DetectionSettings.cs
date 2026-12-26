namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning of the file-characteristics detectors (the "Detection" section of appsettings.json): the entropy increase that counts,
/// the file name suffixes that are suspicious and the file name patterns that look like a ransom demand.
/// The detectors only produce evidence; none of these settings decides that an attack is happening.
/// Research findings, sourced lists and FileGuard's own choices are kept apart on purpose.
/// What research supports: a sudden rise in how random a file's content is is a recognised sign of encryption (CryptoDrop, ICDCS 2016,
/// uses it together with two other indicators), but it is unreliable when used alone, because compressed formats such as ZIP and JPEG are
/// already random-looking, and ransomware that encrypts only parts of a file raises the value too little.
/// What research does not give: a threshold that fits FileGuard. CryptoDrop's difference of 0.1 is a running average over a process's reads
/// and writes, not a comparison of one file with its own baseline, so it cannot be copied here. The values in EntropyIncreaseSettings
/// are therefore FileGuard's own initial placeholders, to be calibrated by experiments with real files.
/// The two lists come from public sources (file-extensions.org, fileinfo.com, Elastio's ransomware library, CISA advisories) and are
/// FileGuard's selection from them; appsettings.json says which. The lists here start empty, so a settings file without them makes the suffix
/// and note detectors report nothing, and the lists in appsettings.json are used as written (they replace, never extend, these).
/// </summary>
public class DetectionSettings
{
    /// <summary>
    /// The entropy increase detector's tuning.
    /// </summary>
    public EntropyIncreaseSettings EntropyIncrease { get; set; } = new();

    /// <summary>
    /// File name suffixes (with the dot, for example ".abc") that mark a created or renamed file as suspicious. Compared without regard to case.
    /// </summary>
    public List<string> SuspiciousSuffixes { get; set; } = [];

    /// <summary>
    /// File name patterns (with the wildcards * and ?) that mark a created or renamed file as a ransom note. They are matched against
    /// the file name only, without regard to case.
    /// </summary>
    public List<string> RansomNotePatterns { get; set; } = [];

    /// <summary>
    /// How long a suffix signal that rests only on "a known file was renamed to a different suffix" is held back before it counts.
    /// If the original name is occupied again by then, the rename was part of a safe save (Word renames the document to ~WRL0002.tmp,
    /// writes the new version, and gives it the original name a moment later) and the signal is dropped. 0 switches the wait off.
    /// A signal for a suffix on the suspicious list is never held back.
    /// </summary>
    public TimeSpan RenameGracePeriod { get; set; } = TimeSpan.FromSeconds(10);
}
