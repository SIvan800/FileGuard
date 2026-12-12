namespace FileGuard.Core.Models;

/// <summary>
/// The known-good snapshot of all the monitored directories, and the central piece of data in FileGuard:
/// everything FileGuard detects later is measured against it.
/// It is created once, kept in baseline.json, and replaced only when the user asks for it (--rebaseline),
/// so changes made by an attacker can never become "trusted" by themselves.
/// </summary>
public sealed record Baseline(
    DateTime CreatedUtc,
    IReadOnlyList<string> MonitoredDirectories,
    IReadOnlyList<BaselineEntry> Entries,
    IReadOnlyList<UnreadableDirectory> UnreadableDirectories);
