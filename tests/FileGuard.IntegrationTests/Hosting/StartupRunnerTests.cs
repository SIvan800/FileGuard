using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.Persistence;
using FileGuard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// Runs the real startup sequence against real temporary directories, so these tests are the Week 1 demo in automated form:
/// first run, second run, --rebaseline, changed directories, and every type of problem that should stop FileGuard.
/// </summary>
public class StartupRunnerTests
{
    // Every monitored directory gets two canary files (the default names), and they are part of the baseline like any other file.
    private const int Canaries = 2;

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
        Assert.Contains("Files total        : 4", output); // two files of the user and two canaries
        Assert.Contains(".txt: 3", output); // notes.txt and the two canaries
        Assert.Contains("Canary files       : 2", output);
        Assert.Contains(".jpg: 1", output);
        Assert.Contains(monitored, output);

        var baseline = await LoadBaselineAsync(settings);
        Assert.NotNull(baseline);
        Assert.Equal(2 + Canaries, baseline.Entries.Count);
        Assert.All(baseline.Entries, e =>
        {
            Assert.Equal(FileReadStatus.Success, e.ReadStatus);
            Assert.Equal(64, e.Sha256!.Length);
            Assert.NotNull(e.Entropy);
        });
    }

    [Fact]
    public async Task FirstRun_TellsTheUserToKeepASafeCopyOfTheBaseline()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));

        var (_, output) = await RunAsync(settings);

        Assert.Contains("We strongly recommend: copy the baseline to a safe place now.", output);
        Assert.Contains(Path.Combine(settings.BaselineDirectory, "baseline.json"), output);
        Assert.Contains("removable drive", output);
        Assert.Contains("put the safe copy back", output);
        Assert.DoesNotContain("SHA", output); // no fingerprint, by decision
    }

    [Fact]
    public async Task FirstRun_TellsTheUserThatFileGuardAddedCanaryFiles_AndThatChangingThemRaisesAnAlert()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));

        var (_, output) = await RunAsync(settings);

        Assert.Contains("FileGuard added decoy", output);
        Assert.Contains("any change to one raises an alert", output);
        Assert.Contains(Path.Combine(settings.MonitoredDirectories[0], FirstCanary), output);
    }

    [Fact]
    public async Task EveryStart_SaysWhereTheAlertsAreRecorded()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));

        var (_, output) = await RunAsync(settings);

        Assert.Contains("recorded for later investigation in the baseline directory, under the name alerts.jsonl", output);
    }

    [Fact]
    public async Task SecondRun_DoesNotRepeatTheCanaryNotice()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));
        await RunAsync(settings);

        var (_, output) = await RunAsync(settings);

        Assert.DoesNotContain("FileGuard added decoy", output);
    }

    [Fact]
    public async Task SecondRun_DoesNotRepeatTheAdviceAboutTheSafeCopy()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));
        await RunAsync(settings);

        var (_, output) = await RunAsync(settings);

        Assert.DoesNotContain("copy the baseline to a safe place", output);
    }

    [Fact]
    public async Task EveryStart_ShowsTheWeightsAndThresholds_AndWhereToChangeThem()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));
        settings.Risk.Weights = new RiskWeights { ChangeRate = 0, EntropyIncrease = 10, SuspiciousSuffix = 20, RansomNote = 20, Canary = 50 };

        var (_, firstOutput) = await RunAsync(settings);
        var (_, secondOutput) = await RunAsync(settings);

        foreach (var output in new[] { firstOutput, secondOutput })
        {
            Assert.Contains("Risk score (0 to 100), calculated from these types of evidence:", output);
            Assert.Contains("Change rate       : 0% (off)", output);
            Assert.Contains("Entropy increase  : 10%", output);
            Assert.Contains("Canary files      : 50%", output);
            Assert.Contains("Info 15, Warning 35, Critical 60", output);
            Assert.Contains("edit \"Risk\" in appsettings.json", output);
        }
    }

    [Fact]
    public async Task WeightsThatDoNotAddUpTo100_StopStartup_AndNameTheTotal()
    {
        using var temp = new TempDirectory();
        var settings = SettingsFor(temp, temp.CreateDirectory("monitored"));
        settings.Risk.Weights.Canary = 30;

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("must add up to 100 (they add up to 110)", output);
        Assert.False(Directory.Exists(settings.BaselineDirectory));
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
        Assert.Contains("Files total        : 2", output); // just the canaries
        Assert.All((await LoadBaselineAsync(settings))!.Entries, e => Assert.True(e.IsCanary));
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
        Assert.Equal(1 + Canaries, (await LoadBaselineAsync(settings))!.Entries.Count);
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
        Assert.Equal(2 + Canaries, (await LoadBaselineAsync(settings))!.Entries.Count);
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
        Assert.Equal(1 + Canaries, (await LoadBaselineAsync(settings))!.Entries.Count);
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
        Assert.Equal(1 + Canaries, (await LoadBaselineAsync(settings))!.Entries.Count);
    }
    private const string FirstCanary = "Important-Notes.txt";
    private const string LastCanary = "Meeting-Notes.txt";

    private static async Task<(int ExitCode, string Output)> RestoreAsync(FileGuardSettings settings)
    {
        await using var services = new ServiceCollection().AddFileGuard(settings).BuildServiceProvider();
        var output = new StringWriter();

        var result = await services.GetRequiredService<StartupRunner>().RestoreCanariesAsync(output);

        return (result.ExitCode, output.ToString());
    }

    [Fact]
    public async Task FirstRun_PlacesTwoCanaryFilesInEveryMonitoredDirectory_AndFlagsThemInTheBaseline()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        temp.CreateFile(@"first\mine.txt", "my own file");
        var settings = SettingsFor(temp, first, second);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Canary files: 4 created, 0 already in place.", output);

        foreach (var directory in new[] { first, second })
        {
            foreach (var name in new[] { FirstCanary, LastCanary })
            {
                var path = Path.Combine(directory, name);
                Assert.Equal(CanaryContent.Bytes.ToArray(), await File.ReadAllBytesAsync(path));
                Assert.Equal(default, File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.ReadOnly | FileAttributes.System)); // an ordinary, visible file
            }
        }

        var baseline = (await LoadBaselineAsync(settings))!;
        Assert.Equal(5, baseline.Entries.Count);
        Assert.Equal(
            [Path.Combine(first, FirstCanary), Path.Combine(first, LastCanary), Path.Combine(second, FirstCanary), Path.Combine(second, LastCanary)],
            baseline.Entries.Where(e => e.IsCanary).Select(e => e.Path).Order(StringComparer.OrdinalIgnoreCase));
        Assert.False(baseline.Entries.Single(e => e.Path == Path.Combine(first, "mine.txt")).IsCanary);
        Assert.All(baseline.Entries.Where(e => e.IsCanary), e => Assert.Equal(CanaryContent.Sha256, e.Sha256));
    }

    [Fact]
    public async Task Canaries_AreOnlyPlacedInTheTopLevel_NotInSubdirectories()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateDirectory(@"monitored\deeper");

        await RunAsync(SettingsFor(temp, monitored));

        Assert.False(File.Exists(Path.Combine(monitored, "deeper", FirstCanary)));
        Assert.Equal(2, Directory.GetFiles(monitored).Length);
    }

    [Fact]
    public async Task ConfiguredCanaryNames_AreUsed()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        settings.Canary.FileNames = ["Budget-Draft.txt"];

        var (exitCode, _) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Equal([Path.Combine(monitored, "Budget-Draft.txt")], Directory.GetFiles(monitored));
    }

    [Fact]
    public async Task InvalidCanaryNames_StopStartup_BeforeAnythingIsWritten()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        settings.Canary.FileNames = [@"sub\canary.txt", "notes.txt", "NOTES.txt"];

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("Canary:FileNames[0]", output);
        Assert.Contains("Canary:FileNames[2]", output);
        Assert.Empty(Directory.GetFiles(monitored));
    }

    [Fact]
    public async Task SecondRun_DoesNotReplaceACanaryThatWasDeleted()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        var baselineFile = Path.Combine(settings.BaselineDirectory, "baseline.json");
        var before = await File.ReadAllBytesAsync(baselineFile);
        File.Delete(Path.Combine(monitored, FirstCanary)); // someone (or something) removes a canary while FileGuard is off

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.False(File.Exists(Path.Combine(monitored, FirstCanary))); // re-creating it would hide the tampering
        Assert.DoesNotContain("Placing the canary files", output);
        Assert.Equal(before, await File.ReadAllBytesAsync(baselineFile));
    }

    [Fact]
    public async Task BaselineFromBeforeCanaries_IsKept_WithANote_AndNoCanariesArePlaced()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        temp.CreateFile(@"monitored\a.txt", "hello");
        var settings = SettingsFor(temp, monitored);
        var oldBaseline = new Baseline(
            DateTime.UtcNow,
            [monitored],
            [new BaselineEntry(Path.Combine(monitored, "a.txt"), ".txt", 5, DateTime.UtcNow, FileReadStatus.Success, "abc", 2.0)],
            []);
        await new JsonBaselineStore(settings.BaselineDirectory).SaveAsync(oldBaseline);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("this baseline has no canary files", output);
        Assert.Contains("--rebaseline", output);
        Assert.Equal([Path.Combine(monitored, "a.txt")], Directory.GetFiles(monitored));
    }

    [Fact]
    public async Task ExistingFileWithACanaryNameAndOtherContent_StopsStartup_AndIsNeverOverwritten()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var mine = temp.CreateFile(@"monitored\" + FirstCanary, "these are my own notes");
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("FileGuard cannot place its canary files", output);
        Assert.Contains(mine, output);
        Assert.Contains("never overwrites", output);
        Assert.Equal("these are my own notes", await File.ReadAllTextAsync(mine));
        Assert.False(File.Exists(Path.Combine(monitored, LastCanary))); // nothing is written while a conflict exists
        Assert.False(File.Exists(Path.Combine(settings.BaselineDirectory, "baseline.json")));
    }

    [Fact]
    public async Task ConflictsInSeveralDirectories_AreAllReportedTogether()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        temp.CreateFile(@"first\" + FirstCanary, "mine");
        temp.CreateFile(@"second\" + LastCanary, "also mine");

        var (exitCode, output) = await RunAsync(SettingsFor(temp, first, second));

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains(Path.Combine(first, FirstCanary), output);
        Assert.Contains(Path.Combine(second, LastCanary), output);
    }

    [Fact]
    public async Task ExistingFileWithExactlyTheCanaryText_IsKeptAndRegistered_NotRewritten()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var existing = Path.Combine(monitored, FirstCanary);
        await File.WriteAllBytesAsync(existing, CanaryContent.Bytes.ToArray());
        var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(existing, oldTime);
        var settings = SettingsFor(temp, monitored);

        var (exitCode, output) = await RunAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Canary files: 1 created, 1 already in place.", output);
        Assert.Equal(oldTime, File.GetLastWriteTimeUtc(existing)); // it was not touched
        Assert.Equal(2, (await LoadBaselineAsync(settings))!.Entries.Count(e => e.IsCanary));
    }

    [Fact]
    public async Task Rebaseline_KeepsIntactCanaries_AndPlacesTheMissingOnes()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        File.Delete(Path.Combine(monitored, LastCanary));

        var (exitCode, output) = await RunAsync(settings, rebaseline: true);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Canary files: 1 created, 1 already in place.", output);
        Assert.True(File.Exists(Path.Combine(monitored, LastCanary)));
        Assert.Equal(2, (await LoadBaselineAsync(settings))!.Entries.Count(e => e.IsCanary));
    }

    [Fact]
    public async Task RestoreCanaries_WritesMissingAndChangedCanariesAgain_WithoutTouchingTheBaseline()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        var baselineFile = Path.Combine(settings.BaselineDirectory, "baseline.json");
        var before = await File.ReadAllBytesAsync(baselineFile);
        var changed = Path.Combine(monitored, FirstCanary);
        var missing = Path.Combine(monitored, LastCanary);
        await File.WriteAllBytesAsync(changed, System.Security.Cryptography.RandomNumberGenerator.GetBytes(3000)); // "encrypted"
        File.Delete(missing);

        var (exitCode, output) = await RestoreAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains($"Restored canary file: {changed}", output);
        Assert.Contains($"Restored canary file: {missing}", output);
        Assert.Contains("Canary files restored: 2. Already intact: 0.", output);
        Assert.Equal(CanaryContent.Bytes.ToArray(), await File.ReadAllBytesAsync(changed));
        Assert.Equal(CanaryContent.Bytes.ToArray(), await File.ReadAllBytesAsync(missing));
        Assert.Equal(before, await File.ReadAllBytesAsync(baselineFile));
    }

    [Fact]
    public async Task RestoreCanaries_LeavesIntactCanariesAlone()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(monitored, FirstCanary), oldTime);

        var (exitCode, output) = await RestoreAsync(settings);

        Assert.Equal(StartupRunner.Success, exitCode);
        Assert.Contains("Canary files restored: 0. Already intact: 2.", output);
        Assert.Equal(oldTime, File.GetLastWriteTimeUtc(Path.Combine(monitored, FirstCanary)));
    }

    [Fact]
    public async Task RestoreCanaries_WritesOnlyTheCanariesOfTheBaseline_NotAFileWithTheSameNameElsewhere()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var elsewhere = temp.CreateFile(@"monitored\sub\" + FirstCanary, "a different file with the same name");
        var settings = SettingsFor(temp, monitored);
        await RunAsync(settings);
        File.Delete(Path.Combine(monitored, FirstCanary));

        await RestoreAsync(settings);

        Assert.Equal("a different file with the same name", await File.ReadAllTextAsync(elsewhere));
        Assert.True(File.Exists(Path.Combine(monitored, FirstCanary)));
    }

    [Fact]
    public async Task RestoreCanaries_WithoutABaseline_ExplainsWhatToDo()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");

        var (exitCode, output) = await RestoreAsync(SettingsFor(temp, monitored));

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("no baseline yet", output);
        Assert.Empty(Directory.GetFiles(monitored));
    }

    [Fact]
    public async Task RestoreCanaries_WithABaselineWithoutCanaries_SaysSo()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var settings = SettingsFor(temp, monitored);
        await new JsonBaselineStore(settings.BaselineDirectory).SaveAsync(new Baseline(DateTime.UtcNow, [monitored], [], []));

        var (exitCode, output) = await RestoreAsync(settings);

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("no canary files", output);
        Assert.Contains("--rebaseline", output);
        Assert.Empty(Directory.GetFiles(monitored));
    }

    [Fact]
    public async Task RestoreCanaries_ForOtherDirectoriesThanTheBaseline_IsRefused()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        await RunAsync(SettingsFor(temp, first));

        var (exitCode, output) = await RestoreAsync(SettingsFor(temp, second));

        Assert.Equal(StartupRunner.Failure, exitCode);
        Assert.Contains("different monitored directories", output);
        Assert.Empty(Directory.GetFiles(second));
    }
}
