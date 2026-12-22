namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// Simulated mass modification: the content of many files is replaced, as fast as possible, by different ordinary content of the SAME TYPE
/// (new text for a text file, a new valid document for a .docx or a PDF, a new picture for an image). Nothing becomes random and no name
/// changes, so only the rate at which files change can give it away. It stands for a program that rewrites files in bulk, such as a
/// ransomware that overwrites with patterns instead of encrypting, or an ordinary tool that regenerates many files.
/// </summary>
public sealed class HighRateModificationScenario : ISimulationScenario
{
    public string Name => "high-rate-modification";

    public string Description => "Rewrites the content of many files as fast as possible with different ordinary content of the same type: no randomness, no renames, only the rate.";

    public bool IsLegitimate => false;

    public async Task RunAsync(SimulationContext context)
    {
        var random = new Random(context.Files.Seed + 1);

        foreach (var path in context.SelectTargets())
        {
            context.Files.Overwrite(path, TestFileGenerator.MakeContent(context.Files.TypeOf(path), random));
            await context.PauseAsync(TimeSpan.Zero);
        }
    }
}
