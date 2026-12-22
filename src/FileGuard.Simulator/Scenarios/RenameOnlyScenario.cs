namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// Simulated renaming only: every file keeps its content and gets a new suffix added (".locked" unless the user gave another). It checks
/// the indicators that do not look at content at all: the suffix change and the rate of changes.
/// </summary>
public sealed class RenameOnlyScenario : ISimulationScenario
{
    public const string DefaultSuffix = ".locked";

    public string Name => "rename-only";

    public string Description => "Renames every file by adding a suffix (--suffix, default .locked) and leaves the content alone.";

    public bool IsLegitimate => false;

    public async Task RunAsync(SimulationContext context)
    {
        var suffix = context.Options.Suffix ?? DefaultSuffix;

        foreach (var path in context.SelectTargets())
        {
            context.DropNoteIn(Path.GetDirectoryName(path)!);
            context.Files.Rename(path, path + suffix);
            await context.PauseAsync(TimeSpan.Zero);
        }
    }
}
