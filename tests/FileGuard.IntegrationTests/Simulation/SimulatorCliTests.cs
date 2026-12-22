using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The command line of the simulator: that each command does its job, that options are read correctly, and that a wrong command line or a
/// refusal gives the right exit code and a message, never a crash.
/// </summary>
public sealed class SimulatorCliTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static async Task<(int ExitCode, string Output)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var exitCode = await SimulatorCli.RunAsync(args, output);
        return (exitCode, output.ToString());
    }

    private string Root => _temp.Combine("sandbox");

    [Fact]
    public async Task Init_Run_AndReset_WorkTogether()
    {
        var init = await RunAsync("init", "--directory", Root, "--files", "20", "--seed", "3");
        var before = SimulationSupport.Snapshot(Sandbox.Open(Root));

        var run = await RunAsync("run", "full-encryption", "--directory", Root, "--suffix", ".locked", "--drop-note");
        var encrypted = SimulationSupport.Snapshot(Sandbox.Open(Root));

        var reset = await RunAsync("reset", "--directory", Root);
        var restored = SimulationSupport.Snapshot(Sandbox.Open(Root));

        Assert.Equal(0, init.ExitCode);
        Assert.Contains("20 test files generated", init.Output);
        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Running full-encryption", run.Output);
        Assert.Contains(encrypted.Keys, name => name.EndsWith(".locked"));
        Assert.Contains(encrypted.Keys, name => name.EndsWith("HOW_TO_DECRYPT.txt"));
        Assert.Equal(0, reset.ExitCode);
        Assert.Equal(before.Keys.Order(), restored.Keys.Order());
    }

    [Fact]
    public async Task List_ShowsEveryScenario_AndMarksTheLegitimateOnes()
    {
        var (exitCode, output) = await RunAsync("list");

        Assert.Equal(0, exitCode);
        Assert.All(ScenarioCatalog.All, scenario => Assert.Contains(scenario.Name, output));
        Assert.Contains("[legitimate]", output);
    }

    [Fact]
    public async Task RunAll_RunsEveryScenario_WithAResetBetweenThem()
    {
        await RunAsync("init", "--directory", Root, "--files", "30");

        var (exitCode, output) = await RunAsync("run", "all", "--directory", Root, "--delay", "0", "--files", "5");

        Assert.Equal(0, exitCode);
        Assert.All(ScenarioCatalog.All, scenario => Assert.Contains($"Running {scenario.Name}", output));
    }

    [Fact]
    public async Task OptionsAreRead_ForPartialEncryption()
    {
        await RunAsync("init", "--directory", Root, "--files", "10");
        var before = SimulationSupport.Snapshot(Sandbox.Open(Root));

        var (exitCode, _) = await RunAsync("run", "partial-encryption", "--directory", Root, "--portion", "1", "--mode", "intermittent", "--delay", "0");

        Assert.Equal(0, exitCode);
        var after = SimulationSupport.Snapshot(Sandbox.Open(Root));
        Assert.All(after.Where(f => !f.Key.StartsWith("pictures")), f => Assert.True(SimulationSupport.Entropy(f.Value) > 7.9)); // a portion of 1 is a full encryption
        Assert.Equal(before.Count, after.Count);
    }

    [Fact]
    public async Task WithoutArguments_TheUsageIsShown_WithExitCode2()
    {
        var (exitCode, output) = await RunAsync();

        Assert.Equal(2, exitCode);
        Assert.Contains("Commands:", output);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("run")]
    [InlineData("run", "nonsense", "--directory", "x")]
    [InlineData("init")]
    [InlineData("init", "--directory")]
    [InlineData("init", "--directory", "x", "--files", "abc")]
    [InlineData("init", "--directory", "x", "--unknown", "1")]
    [InlineData("run", "full-encryption", "--directory", "x", "--suffix", "locked")]
    [InlineData("run", "partial-encryption", "--directory", "x", "--portion", "abc")]
    [InlineData("run", "partial-encryption", "--directory", "x", "--mode", "diagonal")]
    [InlineData("run", "full-encryption", "--directory", "x", "--types", "docx")]
    [InlineData("run", "full-encryption", "--directory", "x", "--types")]
    [InlineData("reset")]
    [InlineData("remove")]
    public async Task AWrongCommandLine_GivesExitCode2_AndTheUsage(params string[] args)
    {
        var (exitCode, output) = await RunAsync(args);

        Assert.Equal(2, exitCode);
        Assert.Contains("Commands:", output);
    }

    [Fact]
    public async Task ARefusal_GivesExitCode1_AndSaysWhy()
    {
        var notSandbox = _temp.CreateDirectory("plain");

        var run = await RunAsync("run", "full-encryption", "--directory", notSandbox);
        var init = await RunAsync("init", "--directory", Path.GetPathRoot(_temp.Root)!);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("not a simulator sandbox", run.Output);
        Assert.Equal(1, init.ExitCode);
        Assert.Contains("drive root", init.Output);
    }

    [Fact]
    public async Task APortionOutsideZeroToOne_IsRefusedWithExitCode1()
    {
        await RunAsync("init", "--directory", Root, "--files", "5");

        var (exitCode, output) = await RunAsync("run", "partial-encryption", "--directory", Root, "--portion", "2");

        Assert.Equal(1, exitCode);
        Assert.Contains("between 0 and 1", output);
    }

    [Fact]
    public async Task Types_LimitTheScenarioToTheSelectedTypes()
    {
        await RunAsync("init", "--directory", Root, "--files", "40");
        var before = SimulationSupport.Snapshot(Sandbox.Open(Root));

        var (exitCode, _) = await RunAsync("run", "full-encryption", "--directory", Root, "--types", "pdf,image", "--delay", "0");

        Assert.Equal(0, exitCode);
        var after = SimulationSupport.Snapshot(Sandbox.Open(Root));
        var changed = before.Where(f => !f.Value.SequenceEqual(after[f.Key])).Select(f => Path.GetExtension(f.Key)).Distinct().Order();
        Assert.Equal([".jpg", ".pdf"], changed);
    }

    [Fact]
    public async Task ResetAfter_PutsTheFilesBack_AndTheDefaultDoesNot()
    {
        await RunAsync("init", "--directory", Root, "--files", "20");
        var before = SimulationSupport.Snapshot(Sandbox.Open(Root));

        await RunAsync("run", "full-encryption", "--directory", Root, "--delay", "0");
        var withoutReset = SimulationSupport.Snapshot(Sandbox.Open(Root));
        var logWithoutReset = Sandbox.Open(Root).Log.Read().Count;

        var (exitCode, output) = await RunAsync("run", "full-encryption", "--directory", Root, "--delay", "0", "--reset-after");
        var withReset = SimulationSupport.Snapshot(Sandbox.Open(Root));

        Assert.NotEqual(before.Values.First(), withoutReset[before.Keys.First()]); // nothing was reset by default
        Assert.Equal(20, logWithoutReset);
        Assert.Equal(0, exitCode);
        Assert.Contains("Reset:", output);
        Assert.All(before, file => Assert.Equal(file.Value, withReset[file.Key]));
        Assert.Empty(Sandbox.Open(Root).Log.Read());
    }

    [Fact]
    public async Task Remove_DeletesTheSandbox_AndSaysSo()
    {
        await RunAsync("init", "--directory", Root, "--files", "10");

        var (exitCode, output) = await RunAsync("remove", "--directory", Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("removed", output);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task Remove_WithAFileItDidNotCreate_LeavesItAndSaysHowToFinish()
    {
        await RunAsync("init", "--directory", Root, "--files", "10");
        var canary = _temp.CreateFile(@"sandbox\testfiles\Important-Notes.txt", "placed by FileGuard");

        var (exitCode, output) = await RunAsync("remove", "--directory", Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("1 other files", output);
        Assert.Contains("run remove again", output);
        Assert.True(File.Exists(canary));
    }

    [Fact]
    public async Task Remove_RefusesADirectoryThatIsNotASandbox()
    {
        var plain = _temp.CreateDirectory("plain");
        var file = _temp.CreateFile(@"plain\mine.txt", "mine");

        var (exitCode, output) = await RunAsync("remove", "--directory", plain);

        Assert.Equal(1, exitCode);
        Assert.Contains("not a simulator sandbox", output);
        Assert.True(File.Exists(file));
    }
}
