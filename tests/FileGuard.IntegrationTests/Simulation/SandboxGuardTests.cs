using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The safety rules of the simulator: it must never touch anything outside the sandbox it created and never a file it did not create.
/// These tests matter more than the scenarios, because a mistake here would damage real files.
/// </summary>
public sealed class SandboxGuardTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Initialize_CreatesTheMarker_TheDirectories_AndTheTestFiles()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);

        Assert.True(File.Exists(Path.Combine(sandbox.Location.Root, SandboxDirectory.MarkerFileName)));
        Assert.True(Directory.Exists(sandbox.Location.DataDirectory));
        Assert.Equal(Path.Combine(sandbox.Location.Root, "testfiles"), sandbox.TestFilesDirectory);
        Assert.Equal(20, sandbox.Files.ListedPaths.Count);
        Assert.Equal(20, Directory.EnumerateFiles(sandbox.TestFilesDirectory, "*", SearchOption.AllDirectories).Count());
        Assert.Empty(sandbox.Log.Read()); // creating the files is setup, not part of an experiment
    }

    [Fact]
    public void TheSimulatorsOwnRecords_AreKeptOutsideTheTestFilesDirectory()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        Assert.DoesNotContain(
            Directory.EnumerateFiles(sandbox.TestFilesDirectory, "*", SearchOption.AllDirectories),
            path => path.Contains("created-files") || path.Contains("actions.jsonl") || path.Contains(SandboxDirectory.MarkerFileName));
    }

    [Fact]
    public void Initialize_WorksInAnExistingEmptyDirectory()
    {
        var root = _temp.CreateDirectory("empty");

        var sandbox = Sandbox.Initialize(root, 10);

        Assert.Equal(10, sandbox.Files.ListedPaths.Count);
    }

    [Fact]
    public void Initialize_RefusesADirectoryThatHasContent_AndLeavesItAlone()
    {
        var file = _temp.CreateFile(@"mine\important.docx", "my own file");

        var ex = Assert.Throws<SandboxException>(() => Sandbox.Initialize(_temp.Combine("mine"), 10));

        Assert.Contains("not empty", ex.Message);
        Assert.Equal("my own file", File.ReadAllText(file));
        Assert.Single(Directory.EnumerateFileSystemEntries(_temp.Combine("mine")));
    }

    [Fact]
    public void Initialize_RefusesADriveRoot()
    {
        var driveRoot = Path.GetPathRoot(_temp.Root)!;

        var ex = Assert.Throws<SandboxException>(() => Sandbox.Initialize(driveRoot, 10));

        Assert.Contains("drive root", ex.Message);
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.UserProfile)]
    [InlineData(Environment.SpecialFolder.MyDocuments)]
    [InlineData(Environment.SpecialFolder.Windows)]
    [InlineData(Environment.SpecialFolder.ProgramFiles)]
    public void Initialize_RefusesProtectedDirectories_AndTheDirectoriesAboveThem(Environment.SpecialFolder location)
    {
        var protectedPath = Environment.GetFolderPath(location);

        Assert.Throws<SandboxException>(() => Sandbox.Initialize(protectedPath, 10));
        Assert.Throws<SandboxException>(() => Sandbox.Initialize(Path.GetDirectoryName(protectedPath)!, 10));
    }

    [Fact]
    public void Open_RefusesADirectoryWithoutTheMarker()
    {
        var directory = _temp.CreateDirectory("not-a-sandbox");
        _temp.CreateFile(@"not-a-sandbox\testfiles\a.txt", "content");

        var ex = Assert.Throws<SandboxException>(() => Sandbox.Open(directory));

        Assert.Contains("not a simulator sandbox", ex.Message);
    }

    [Fact]
    public void Open_RefusesAMarkerThatWasChanged()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        File.WriteAllText(sandbox.Location.MarkerPath, "something else");

        Assert.Throws<SandboxException>(() => Sandbox.Open(sandbox.Location.Root));
    }

    [Fact]
    public void Open_RefusesTheSandboxWhenReachedThroughADirectoryLink()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var link = _temp.CreateJunction("link", sandbox.Location.Root);

        var ex = Assert.Throws<SandboxException>(() => Sandbox.Open(link));

        Assert.Contains("link", ex.Message);
    }

    [Fact]
    public void Open_ReadsTheListOfFilesThatWasSaved()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 12, seed: 5);

        var reopened = Sandbox.Open(sandbox.Location.Root);

        Assert.Equal(sandbox.Files.ListedPaths, reopened.Files.ListedPaths);
        Assert.Equal(5, reopened.Files.Seed);
        Assert.Equal(12, reopened.Files.FileCount);
    }

    // ---- the rules for single files

    [Fact]
    public void APathOutsideTheTestFilesDirectory_IsRefused_EvenWithDotsInIt()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var outside = _temp.CreateFile(@"outside\secret.txt", "secret");

        Assert.Throws<SandboxException>(() => sandbox.Files.Create(Path.Combine(sandbox.TestFilesDirectory, @"..\escaped.txt"), [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Create(_temp.Combine(@"outside\new.txt"), [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Overwrite(outside, [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Delete(outside));
        Assert.Throws<SandboxException>(() => sandbox.Files.Borrow(outside));
        Assert.Equal("secret", File.ReadAllText(outside));
        Assert.False(File.Exists(Path.Combine(sandbox.Location.Root, "escaped.txt")));
    }

    [Fact]
    public void AFileInTheTestFilesDirectoryThatTheSimulatorDidNotCreate_IsNeverTouched()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var mine = _temp.CreateFile(@"sandbox\testfiles\mine.txt", "my own file");

        Assert.Throws<SandboxException>(() => sandbox.Files.ReadAll(mine));
        Assert.Throws<SandboxException>(() => sandbox.Files.Overwrite(mine, [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Rename(mine, mine + ".locked"));
        Assert.Throws<SandboxException>(() => sandbox.Files.Delete(mine));
        Assert.Equal("my own file", File.ReadAllText(mine));
    }

    [Fact]
    public void ABorrowedFile_MayBeTouched_ButOnlyThatFile()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var canary = _temp.CreateFile(@"sandbox\testfiles\Important-Notes.txt", "canary text");
        var other = _temp.CreateFile(@"sandbox\testfiles\other.txt", "other");

        sandbox.Files.Borrow(canary);
        sandbox.Files.Overwrite(canary, [1, 2, 3]);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(canary));
        Assert.Throws<SandboxException>(() => sandbox.Files.Overwrite(other, [9]));
    }

    [Fact]
    public void ARenameCannotReplaceAFileThatIsNotTheSimulators()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var mine = _temp.CreateFile(@"sandbox\testfiles\documents\mine.txt", "my own file");
        var generated = sandbox.Files.ListedPaths.First();

        Assert.Throws<SandboxException>(() => sandbox.Files.Rename(generated, mine));
        Assert.Throws<SandboxException>(() => sandbox.Files.Rename(generated, mine, replaceExisting: true));
        Assert.Equal("my own file", File.ReadAllText(mine));
    }

    [Fact]
    public void ADirectoryLinkInsideTheTestFilesDirectory_IsNeverFollowed()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var outside = _temp.CreateDirectory("outside");
        var secret = _temp.CreateFile(@"outside\secret.txt", "secret");
        _temp.CreateJunction(@"sandbox\testfiles\escape", outside);

        Assert.Throws<SandboxException>(() => sandbox.Files.Create(Path.Combine("escape", "new.txt"), [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Overwrite(Path.Combine(sandbox.TestFilesDirectory, "escape", "secret.txt"), [1]));
        Assert.Throws<SandboxException>(() => sandbox.Files.Delete(Path.Combine(sandbox.TestFilesDirectory, "escape", "secret.txt")));
        Assert.Equal("secret", File.ReadAllText(secret));
        Assert.False(File.Exists(Path.Combine(outside, "new.txt")));
    }

    [Fact]
    public async Task AScenarioNeverTouchesAFileItDidNotCreate_NorFollowsALink()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var mine = _temp.CreateFile(@"sandbox\testfiles\mine.txt", "my own file");
        var outside = _temp.CreateDirectory("outside");
        var secret = _temp.CreateFile(@"outside\secret.txt", "secret");
        _temp.CreateJunction(@"sandbox\testfiles\escape", outside);

        foreach (var scenario in ScenarioCatalog.All.Where(s => s.Name != "slow-encryption"))
        {
            await SimulationSupport.RunAsync(sandbox, scenario.Name);
            sandbox.Reset();
        }

        Assert.Equal("my own file", File.ReadAllText(mine));
        Assert.Equal("secret", File.ReadAllText(secret));
        Assert.Equal(["secret.txt"], Directory.GetFiles(outside).Select(Path.GetFileName));
    }

    [Fact]
    public void Reset_LeavesFilesThatAreNotOnTheList_AndSaysHowMany()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        _temp.CreateFile(@"sandbox\testfiles\mine.txt", "my own file");
        _temp.CreateFile(@"sandbox\testfiles\Important-Notes.txt", "canary");

        var untouched = sandbox.Reset();

        Assert.Equal(2, untouched);
        Assert.Equal("my own file", File.ReadAllText(_temp.Combine(@"sandbox\testfiles\mine.txt")));
    }

    // ---- canary-named files: what the simulator created is its own, what FileGuard placed is not

    [Fact]
    public void ACanaryNamedFileThatTheSimulatorCreated_IsDeletedByResetAndRemove_ButOneThatWasNotIsNeverDeleted()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);
        var ownCanary = Path.Combine(sandbox.TestFilesDirectory, "Important-Notes.txt");
        sandbox.Files.Create(ownCanary, "created by the simulator"u8.ToArray()); // on its list
        var foreignCanary = _temp.CreateFile(@"sandbox\testfiles\Meeting-Notes.txt", "placed by FileGuard"); // not on its list

        var untouched = sandbox.Reset();

        Assert.Equal(1, untouched);
        Assert.False(File.Exists(ownCanary));
        Assert.Equal("placed by FileGuard", File.ReadAllText(foreignCanary));

        sandbox.Files.Create(ownCanary, "created again"u8.ToArray());
        var leftover = sandbox.Remove();

        Assert.Equal(1, leftover);
        Assert.False(File.Exists(ownCanary));
        Assert.Equal("placed by FileGuard", File.ReadAllText(foreignCanary));
        Assert.Empty(sandbox.Files.ListedPaths);
        Assert.True(File.Exists(sandbox.Location.MarkerPath)); // the sandbox stays, so that remove can be run again
    }

    [Fact]
    public void Remove_DeletesEverythingTheSimulatorCreated_IncludingTheSandboxDirectory_WhenNothingElseIsThere()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);

        var leftover = sandbox.Remove();

        Assert.Equal(0, leftover);
        Assert.False(Directory.Exists(sandbox.Location.Root));
    }

    [Fact]
    public void Remove_CanBeRunAgain_OnceTheLeftoverFilesAreGone()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);
        var foreign = _temp.CreateFile(@"sandbox\testfiles\mine.txt", "my own file");
        Assert.Equal(1, sandbox.Remove());

        File.Delete(foreign);
        var again = Sandbox.Open(sandbox.Location.Root).Remove();

        Assert.Equal(0, again);
        Assert.False(Directory.Exists(sandbox.Location.Root));
    }

    [Fact]
    public void Remove_KeepsADirectoryThatHoldsOtherThingsNextToTheSandbox()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);
        var other = _temp.CreateFile(@"sandbox\notes-of-mine.txt", "next to the sandbox, not in it");

        Assert.Equal(0, sandbox.Remove());

        Assert.True(File.Exists(other));
        Assert.False(File.Exists(sandbox.Location.MarkerPath));
        Assert.False(Directory.Exists(sandbox.TestFilesDirectory));
    }
}
