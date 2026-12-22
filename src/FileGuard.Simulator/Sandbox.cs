namespace FileGuard.Simulator;

/// <summary>
/// A sandbox ready for use: its directory with the safety rules, the files in it, and the action log. This is what the command line and the
/// tests use to set up an experiment (<see cref="Initialize"/>), run a scenario (<see cref="RunAsync"/>) and put everything back (<see cref="Reset"/>).
/// </summary>
public sealed class Sandbox
{
    public const int DefaultFileCount = 150;
    public const int DefaultSeed = 1;

    private Sandbox(SandboxDirectory directory)
    {
        Location = directory;
        Log = new ActionLog(directory.ActionLogPath);
        Files = new SandboxFiles(directory, Log);
    }

    public SandboxDirectory Location { get; }

    public SandboxFiles Files { get; }

    public ActionLog Log { get; }

    /// <summary>
    /// The directory FileGuard should monitor: the test files.
    /// </summary>
    public string TestFilesDirectory => Location.TestFilesDirectory;

    /// <summary>
    /// Creates a new sandbox in a new or empty directory and fills it with generated test files.
    /// </summary>
    public static Sandbox Initialize(string root, int fileCount = DefaultFileCount, int seed = DefaultSeed)
    {
        if (fileCount < 1)
        {
            throw new SandboxException("The number of files must be at least 1.");
        }

        var sandbox = new Sandbox(SandboxDirectory.Create(root));
        sandbox.Generate(fileCount, seed);
        return sandbox;
    }

    public static Sandbox Open(string root) => new(SandboxDirectory.Open(root));

    /// <summary>
    /// Runs one scenario. Canary files are borrowed first if the options ask for it. The list of files is saved at the end even if the
    /// scenario fails or is cancelled.
    /// </summary>
    public async Task RunAsync(ISimulationScenario scenario, ScenarioOptions options, CancellationToken cancellationToken = default)
    {
        Files.CurrentScenario = scenario.Name;

        try
        {
            if (options.HitCanaries)
            {
                foreach (var name in options.CanaryNames)
                {
                    Files.Borrow(Path.Combine(TestFilesDirectory, name));
                }
            }

            await scenario.RunAsync(new SimulationContext(Files, options, cancellationToken));
        }
        finally
        {
            Files.Save();
        }
    }

    /// <summary>
    /// Deletes the files of the experiment and generates the same ones again, and starts a new action log. Files that are not on the
    /// simulator's list (the user's own files, FileGuard's canary files) are not touched; their number is returned.
    /// </summary>
    public int Reset()
    {
        var untouched = Files.DeleteAllListed();
        Generate(Files.FileCount > 0 ? Files.FileCount : DefaultFileCount, Files.Seed);
        return untouched;
    }

    /// <summary>
    /// Removes the sandbox: every file the simulator created, the directories left empty, its own records and the marker. Files that the
    /// simulator did not create (the user's own, or FileGuard's canary files) are never deleted. If there are any, the sandbox is left in
    /// place, without the files it created, so that "remove" can be run again after they are gone; the number of them is returned.
    /// When nothing is left over the whole sandbox directory disappears and 0 is returned.
    /// </summary>
    public int Remove()
    {
        var leftover = Files.DeleteAllListed();
        Files.Save();

        if (leftover > 0)
        {
            return leftover;
        }

        File.Delete(Location.CreatedFilesPath);
        File.Delete(Location.ActionLogPath);
        System.IO.Directory.Delete(Location.DataDirectory);
        System.IO.Directory.Delete(Location.TestFilesDirectory);
        File.Delete(Location.MarkerPath);

        if (!System.IO.Directory.EnumerateFileSystemEntries(Location.Root).Any())
        {
            System.IO.Directory.Delete(Location.Root);
        }

        return 0;
    }

    private void Generate(int fileCount, int seed)
    {
        Files.CurrentScenario = "setup";
        TestFileGenerator.Generate(Files, fileCount, seed);
        Files.Save();
        Log.Clear();
    }
}
