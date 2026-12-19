namespace FileGuard.Core.Models;

/// <summary>
/// Evidence that a file name ends the way ransomware names its victims' files, or that a known file was renamed to a different suffix.
/// Suffix is the one the file has now (with its dot, as written); OldSuffix is the one before a rename, and is null when
/// the change was not a rename of a known file. MatchedRules says which of the two rules fired. One signal covers both rules,
/// so a rename to ".locked" counts once, not twice.
/// </summary>
public sealed record SuspiciousSuffixSignal(
    string Path,
    DateTimeOffset DetectedAt,
    string Suffix,
    string? OldSuffix,
    SuffixRules MatchedRules,
    string? OldPath = null) : DetectionSignal(Path, DetectedAt, OldPath);
