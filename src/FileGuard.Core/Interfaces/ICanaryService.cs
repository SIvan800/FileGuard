using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for the canary use cases: "place the canary files" (when a baseline is created) and "put the damaged canary files back"
/// (the --restore-canaries option). StartupRunner depends only on this contract, so the startup sequence can be tested with a fake.
/// </summary>
public interface ICanaryService
{
    /// <summary>
    /// Makes sure every monitored directory has its canary files: missing ones are created, ones that already contain exactly the canary text
    /// are kept, and a file with a canary's name but other content is a problem (nothing is written then).
    /// </summary>
    Task<CanaryPlanting> PlantAsync(IReadOnlyList<string> monitoredDirectories, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the canary text again to every canary of the baseline that is missing or has been changed.
    /// Only paths that the baseline flags as canaries are ever written.
    /// </summary>
    Task<CanaryRestoration> RestoreAsync(Baseline baseline, CancellationToken cancellationToken = default);
}
