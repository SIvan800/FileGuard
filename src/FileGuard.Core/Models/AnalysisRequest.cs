namespace FileGuard.Core.Models;

/// <summary>
/// A work item of the monitoring pipeline: "look at this path". The analyzer reads the file as it is now
/// and compares it with what FileGuard knows; the request carries no opinion about what happened.
/// OldPath is set when the watcher reported a rename, and Attempt counts how many times the read was already tried
/// (0 for a fresh request), which is what RetryPolicy uses to decide whether to try again.
/// </summary>
public sealed record AnalysisRequest(string Path, string? OldPath, AnalysisSource Source, int Attempt = 0);
