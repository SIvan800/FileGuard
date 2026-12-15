namespace FileGuard.Core.Settings;

/// <summary>
/// The tuning of the entropy increase detector: how much more random a file must have become, compared with its approved baseline,
/// and how large a file must be for its entropy to mean anything.
/// Both shipped values are FileGuard's own initial placeholders. They are NOT thresholds taken from research (see DetectionSettings).
/// </summary>
public class EntropyIncreaseSettings
{
    /// <summary>
    /// The smallest rise in entropy, in bits per byte (the scale is 0 to 8), that is reported. Placeholder: 2.0.
    /// </summary>
    public double MinimumIncrease { get; set; } = 2.0;

    /// <summary>
    /// Files smaller than this, in the baseline or now, are ignored by the entropy detector, because the entropy of a few bytes is
    /// dominated by chance. Placeholder: 1024 bytes.
    /// </summary>
    public long MinimumFileSizeBytes { get; set; } = 1024;
}
