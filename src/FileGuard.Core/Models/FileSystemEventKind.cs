namespace FileGuard.Core.Models;

/// <summary>
/// The four kinds of notification the operating system gives about a monitored path.
/// </summary>
public enum FileSystemEventKind
{
    Created,
    Changed,
    Deleted,
    Renamed,
}
