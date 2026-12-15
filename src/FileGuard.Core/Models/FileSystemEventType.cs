namespace FileGuard.Core.Models;

/// <summary>
/// The four types of notification the operating system gives about a monitored path.
/// </summary>
public enum FileSystemEventType
{
    Created,
    Changed,
    Deleted,
    Renamed,
}
