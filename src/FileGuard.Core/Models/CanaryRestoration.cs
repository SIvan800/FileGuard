namespace FileGuard.Core.Models;

/// <summary>
/// The outcome of restoring the canary files: the paths that were written again (they were missing or had been changed),
/// how many were already intact, and the problems that prevented a restore.
/// </summary>
public sealed record CanaryRestoration(IReadOnlyList<string> Restored, int Intact, IReadOnlyList<string> Problems);
