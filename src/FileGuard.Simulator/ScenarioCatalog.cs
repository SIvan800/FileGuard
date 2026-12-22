using FileGuard.Simulator.Scenarios;

namespace FileGuard.Simulator;

/// <summary>
/// The list of all scenarios the simulator knows, in the order they are shown and run by "run all".
/// </summary>
public static class ScenarioCatalog
{
    public static IReadOnlyList<ISimulationScenario> All { get; } =
    [
        new HighRateModificationScenario(),
        new EncryptionScenario(
            "full-encryption",
            "Overwrites every file with random bytes as fast as possible; with --suffix .locked each file is also renamed.",
            defaultFiles: null,
            defaultDelay: TimeSpan.Zero),
        new PartialEncryptionScenario(),
        new EncryptionScenario(
            "slow-encryption",
            "Like full-encryption, but one file every 30 s (--delay) and only 20 files (--files), about 10 minutes: a low-and-slow attack.",
            defaultFiles: 20,
            defaultDelay: TimeSpan.FromSeconds(30)),
        new RenameOnlyScenario(),
        new LegitimateSessionScenario(),
        new LegitimateCopyScenario(),
        new LegitimateExtractionScenario(),
    ];

    public static ISimulationScenario? Find(string name) =>
        All.FirstOrDefault(scenario => string.Equals(scenario.Name, name, StringComparison.OrdinalIgnoreCase));
}
