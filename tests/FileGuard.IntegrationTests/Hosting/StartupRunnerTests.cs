using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.Persistence;
using FileGuard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// Runs the real startup sequence against real temporary directories, so these tests are the Week 1 demo in automated form:
/// first run, second run, --rebaseline, changed directories, and every kind of problem that should stop FileGuard.
/// </summary>
public class StartupRunnerTests
{
    private static FileGuardSettings SettingsFor(TempDirectory temp, params string[] monitored) => new()
    {
        MonitoredDirectories = [.. monitored],
        BaselineDirectory = temp.Combine("baseline"),
    };

    private static async Task<(int ExitCode, string Output)> RunAsync(FileGuardSettings settings, bool rebaseline = false)
    {
        await using var services = new ServiceCollection().AddFileGuard(settings).BuildServiceProvider();
        var output = new StringWriter();

        var result = await services.GetRequiredService<StartupRunner>().RunAsync(rebaseline, output);

        return (result.ExitCode, output.ToString());
    }

    private static Task<Baseline?> LoadBaselineAsync(FileGuardSettings settings) =>
        new JsonBaselineStore(settings.BaselineDirectory).LoadAsync();

    [Fact]
    public async Task FirstRun_CreatesBaselineJson_AndPrintsASummary()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\notes.txt", "hello");
        temp.CreateFile(@"monitored\photos\Beach.JPG", "pretend this is a photo");
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.True(File.Exists(Path.Combine(settings.BaselineDirectory, "baseline.json")));
        Assert.Contains("Baseline created and saved", output);
        Assert.Contains("Files total        : 2", output);
        Assert.Contains(".txt: 1", output);
        Assert.Contains(".jpg: 1", output);
        Assert.Contains(monitored, output);

        var baseline = await LoadBaselineAsync(settings);
        Assert.NotNull(baseline);
        Assert.Equal(2, baseline.Entries.Count);
        Assert.All(baseline.Entries, e =>
        {
            Assert.Equal(FileReadStatus.Success, e.ReadStatus);
            Assert.Equal(64, e.Sha256!.Length);
            Assert.NotNull(e.Entropy);
        });
    }

    [Fact]
    public async Task FirstRun_ListsUnreadableFilesInTheSummary_AndStillSucceeds()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\fine.txt");
        var busy = temp.CreateFile(@"monitored\busy.db");
        using var exclusive = new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Unreadable files   : 1", output);
        Assert.Contains("Files that could not be read (1)", output);
        Assert.Contains($"{busy} - locked by another program", output);

        var baseline = await LoadBaselineAsync(settings);
        Assert.Equal(FileReadStatus.Locked, baseline!.Entries.Single(e => e.Path == busy).ReadStatus);
    }

    [Fact]
    public async Task EmptyMonitoredDirectory_StillGivesABaseline()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Files total        : 0", output);
        Assert.Empty((await LoadBaselineAsync(settings))!.Entries);
    }

    [Fact]
    public async Task SecondRun_KeepsTheExistingBaseline_EvenIfFilesChangedInTheMeantime()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\original.txt");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        var baselineFile = Path.Combine(settings.BaselineDirectory, "baseline.json");
        var before = await File.ReadAllBytesAsync(baselineFile);

        temp.CreateFile(@"monitored\added-later.txt");
        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Existing baseline loaded", output);
        Assert.Equal(before, await File.ReadAllBytesAsync(baselineFile));
        Assert.Single((await LoadBaselineAsync(settings))!.Entries);
    }

    [Fact]
    public async Task Rebaseline_BuildsANewBaselineThatIncludesNewFiles()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\original.txt");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);

        temp.CreateFile(@"monitored\added-later.txt");
        var (exitCode, output) = await RunAsync(settings, rebaseline: true);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Baseline created and saved", output);
        Assert.Equal(2, (await LoadBaselineAsync(settings))!.Entries.Count);
    }

    [Fact]
    public async Task ChangedMonitoredDirectories_StopWithAMessageAboutRebaseline_AndKeepTheOldBaseline()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        temp.CreateFile(@"first\a.txt");
        var settings = SettingsFor(temp, first);
        await RunAsync(settings);
        var baselineFile = Path.Combine(settings.BaselineDirectory, "baseline.json");
        var before = await File.ReadAllBytesAsync(baselineFile);

        var (exitCode, output) = await RunAsync(SettingsFor(temp, second));

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("different monitored directories", output);
        Assert.Contains("--rebaseline", output);
        Assert.Equal(before, await File.ReadAllBytesAsync(baselineFile));
    }

    [Fact]
    public async Task ChangedDirectories_WithRebaseline_AreAccepted()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        temp.CreateFile(@"second\b.txt");
        await RunAsync(SettingsFor(temp, first));

        var settings = SettingsFor(temp, second);
        var (exitCode, _) = await RunAsync(settings, rebaseline: true);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Equal([second], (await LoadBaselineAsync(settings))!.MonitoredDirectories);
    }

    [Fact]
    public async Task InvalidSettings_StopWithAllTheProblems_BeforeTouchingTheDisk()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, "relative-directory", "");

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("settings in appsettings.json are not valid", output);
        Assert.Contains("not a full path", output);
        Assert.Contains("is empty", output);
        Assert.False(Directory.Exists(settings.BaselineDirectory));
    }

    [Fact]
    public async Task MissingMonitoredDirectory_StopsAndCreatesNoBaseline()
    {
        using var temp = new TempDirectory();
        var missing = temp.Combine("missing");
        var settings = SettingsFor(temp, missing);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("cannot use these directories", output);
        Assert.Contains($"'{missing}' does not exist", output);
        Assert.False(File.Exists(Path.Combine(settings.BaselineDirectory, "baseline.json")));
    }

    [Fact]
    public async Task DamagedBaseline_StopsAndSuggestsRebaseline_ThenRebaselineRepairsIt()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\a.txt");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        await File.WriteAllTextAsync(Path.Combine(settings.BaselineDirectory, "baseline.json"), "{ damaged");

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("damaged", output);
        Assert.Contains("--rebaseline", output);

        var (repairedExitCode, _) = await RunAsync(settings, rebaseline: true);
        Assert.Equal(StartupRunner.Success, repairedExitCode);
        Assert.Single((await LoadBaselineAsync(settings))!.Entries);
    }

    [Fact]
    public async Task DirectoryThatCannotBeListed_IsReportedInTheSummary()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\open\a.txt");
        var secret = temp.CreateDirectory(@"monitored\secret");
        temp.CreateFile(@"monitored\secret\hidden.txt");
        using var denied = DeniedAccess.ToDirectory(secret, System.Security.AccessControl.FileSystemRights.ListDirectory);
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Directories that could not be listed (1)", output);
        Assert.Contains($"{secret} - Access denied", output);
        Assert.Single((await LoadBaselineAsync(settings))!.Entries);
    }
}
