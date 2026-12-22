namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// A user extracting an archive or checking out a project: many small new text files appear within seconds (120 unless --files says
/// otherwise; --types does not apply, the files are always text). It is called legitimate, but it is a KNOWN FALSE POSITIVE for the change-rate indicator, which cannot tell it apart from
/// an attack by rate alone; the experiment records what FileGuard says about it instead of expecting silence.
/// </summary>
public sealed class LegitimateExtractionScenario : ISimulationScenario
{
    public string Name => "legit-extract";

    public string Description => "Extracts many small new files (--files, default 120) into a new directory within seconds. A known false positive for the change rate.";

    public bool IsLegitimate => true;

    public async Task RunAsync(SimulationContext context)
    {
        var random = new Random(context.Files.Seed + 3);
        var count = context.Options.Files ?? 120;

        for (var number = 1; number <= count; number++)
        {
            var directory = Path.Combine(context.Files.TestFilesDirectory, "extracted", $"module-{number % 8}");
            context.Files.Create(Path.Combine(directory, $"source-{number:000}.txt"), SampleText.Make(random, random.Next(500, 6_000)));
            await context.PauseAsync(TimeSpan.Zero);
        }
    }
}
