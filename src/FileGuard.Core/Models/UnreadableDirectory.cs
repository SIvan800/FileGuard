namespace FileGuard.Core.Models;

/// <summary>
/// A directory whose contents could not be listed, usually because Windows denied access.
/// It is recorded so the user is told which parts of the monitored directories are NOT covered by the baseline.
/// </summary>
public sealed record UnreadableDirectory(string Path, string Reason);
