namespace FileGuard.Core.Models;

/// <summary>
/// A verified difference: the analyzer read the file and ChangeTracker confirmed that it differs from what was known.
/// This is the output of the monitoring pipeline and the input that the detectors of later weeks will examine.
/// It therefore carries both sides of the comparison: the fingerprint read just now (null for a deletion)
/// and the baseline entry for the file (null if the baseline never knew the file).
/// For a rename, OldPath is the previous path.
/// </summary>
public sealed record FileChange(
    ChangeKind Kind,
    string Path,
    string? OldPath,
    DateTimeOffset DetectedAt,
    FileFingerprint? Current,
    BaselineEntry? Baseline);
