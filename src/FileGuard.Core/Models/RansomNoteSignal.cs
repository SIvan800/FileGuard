namespace FileGuard.Core.Models;

/// <summary>
/// Evidence that a file appeared whose name looks like a ransom demand. Pattern is the configured pattern that the file name matched.
/// </summary>
public sealed record RansomNoteSignal(
    string Path,
    DateTimeOffset DetectedAt,
    string Pattern,
    string? OldPath = null) : DetectionSignal(Path, DetectedAt, OldPath);
