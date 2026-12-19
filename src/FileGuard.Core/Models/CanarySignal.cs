namespace FileGuard.Core.Models;

/// <summary>
/// Evidence that a canary file was touched. A canary is a decoy that FileGuard planted and that nothing else has a reason to use,
/// so any change to it is a strong sign that something is going through the files without the user's knowledge.
/// Type says what happened to it: Modified, Deleted, Renamed (OldPath is then the canary's own path and Path is where it went),
/// or Created (the canary's path was filled again with different content).
/// </summary>
public sealed record CanarySignal(
    string Path,
    DateTimeOffset DetectedAt,
    ChangeType Type,
    string? OldPath) : DetectionSignal(Path, DetectedAt, OldPath);
