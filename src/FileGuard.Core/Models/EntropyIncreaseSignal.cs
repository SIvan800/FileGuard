namespace FileGuard.Core.Models;

/// <summary>
/// Evidence that a file now looks much more random than the approved version of it did, which is what encryption does to content.
/// It carries both entropy values (bits per byte, 0 to 8) so that whoever reads it can see how big the jump was.
/// </summary>
public sealed record EntropyIncreaseSignal(
    string Path,
    DateTimeOffset DetectedAt,
    double BaselineEntropy,
    double CurrentEntropy,
    string? OldPath = null) : DetectionSignal(Path, DetectedAt, OldPath)
{
    /// <summary>
    /// How many bits per byte the entropy rose compared with the baseline.
    /// </summary>
    public double Increase => CurrentEntropy - BaselineEntropy;
}
