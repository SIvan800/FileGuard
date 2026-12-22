namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// A user copying a batch of files into a backup directory (30 files unless --files says otherwise, of the types selected with --types).
/// The copies are new files with the same content as the originals, so there is no entropy jump and no suffix change; only the number
/// of new files is unusual.
/// </summary>
public sealed class LegitimateCopyScenario : ISimulationScenario
{
    public string Name => "legit-copy";

    public string Description => "Copies a batch of files (--files, default 30, of the selected --types) into a backup-copy directory.";

    public bool IsLegitimate => true;

    public async Task RunAsync(SimulationContext context)
    {
        var count = context.Options.Files ?? 30;

        foreach (var path in context.Files.ListedPathsOf(context.Options.Types).Take(count).ToList())
        {
            var destination = Path.Combine(context.Files.TestFilesDirectory, "backup-copy", Path.GetFileName(path));
            context.Files.Create(destination, context.Files.ReadAll(path), context.Files.TypeOf(path));
            await context.PauseAsync(TimeSpan.Zero);
        }
    }
}
