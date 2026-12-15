namespace FileGuard.Core.Models;

/// <summary>
/// A message on the first queue of the monitoring pipeline: "something happened to this path at this time".
/// WatcherSource creates it from the operating system's notification, and EventDispatcher consumes it.
/// It is only a hint: it says nothing about what is in the file now, which is why the analyzer always looks at the file itself.
/// For a rename, OldPath holds the previous path.
/// </summary>
public sealed record FileSystemEvent(FileSystemEventType Type, string Path, string? OldPath, DateTimeOffset Timestamp);
