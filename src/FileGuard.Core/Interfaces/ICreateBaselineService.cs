using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for "take a snapshot of the monitored directories".
/// StartupRunner depends only on this contract, so the startup sequence can be tested with a fake snapshot
/// instead of reading real files.
/// </summary>
public interface ICreateBaselineService
{
    /// <summary>
    /// Enumerates the monitored directories, fingerprints every file in them, and returns the resulting baseline.
    /// </summary>
    Task<Baseline> CreateAsync(IReadOnlyList<string> monitoredDirectories, CancellationToken cancellationToken = default);
}
