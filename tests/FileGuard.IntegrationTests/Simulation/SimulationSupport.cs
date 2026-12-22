using FileGuard.Core.Detection;
using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// Helpers shared by the simulator tests: a sandbox in a temporary directory, a copy of its files to compare with, and the entropy of a file.
/// </summary>
internal static class SimulationSupport
{
    public static Sandbox NewSandbox(TempDirectory temp, int files = 30, int seed = 1) =>
        Sandbox.Initialize(temp.Combine("sandbox"), files, seed);

    /// <summary>
    /// The content of every file in the test files directory, by path relative to it.
    /// </summary>
    public static Dictionary<string, byte[]> Snapshot(Sandbox sandbox) =>
        Directory.EnumerateFiles(sandbox.TestFilesDirectory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(sandbox.TestFilesDirectory, path), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    public static double Entropy(ReadOnlySpan<byte> content)
    {
        var counts = new long[256];
        foreach (var value in content)
        {
            counts[value]++;
        }

        return EntropyCalculator.Calculate(counts);
    }

    public static ScenarioOptions NoDelay() => new() { Delay = TimeSpan.Zero };

    public static Task RunAsync(Sandbox sandbox, string scenario, ScenarioOptions? options = null) =>
        sandbox.RunAsync(ScenarioCatalog.Find(scenario)!, options ?? NoDelay());
}
