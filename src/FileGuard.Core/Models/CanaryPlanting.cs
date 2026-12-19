namespace FileGuard.Core.Models;

/// <summary>
/// The outcome of planting the canary files: the full paths of all the canaries (they become flagged entries in the baseline),
/// how many were created and how many were already in place with exactly the canary text, and the problems that stopped the planting.
/// When Problems is not empty nothing is guaranteed about the other values, and FileGuard stops.
/// </summary>
public sealed record CanaryPlanting(IReadOnlyList<string> CanaryPaths, int Created, int Kept, IReadOnlyList<string> Problems);
