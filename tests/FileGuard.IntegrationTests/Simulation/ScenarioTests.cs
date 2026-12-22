using System.Diagnostics;
using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// Each scenario does what it says it does, checked on the files themselves and on the action log: the entropy of the content, the names,
/// and which files were touched. FileGuard is not involved; this checks the simulator.
/// </summary>
public sealed class ScenarioTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static bool IsPicture(string relativePath) => TypeOf(relativePath) == TestFileType.Image;

    // The type of a generated file by its name, as long as it has not been given a suffix by an attack.
    private static TestFileType TypeOf(string relativePath) => Path.GetExtension(relativePath).ToLowerInvariant() switch
    {
        ".docx" => TestFileType.Office,
        ".pdf" => TestFileType.Pdf,
        ".jpg" => TestFileType.Image,
        _ => TestFileType.Text,
    };

    [Fact]
    public void EveryScenario_HasAUniqueName_AFindableName_AndTheDocumentedType()
    {
        Assert.Equal(ScenarioCatalog.All.Count, ScenarioCatalog.All.Select(s => s.Name).Distinct().Count());
        Assert.All(ScenarioCatalog.All, s => Assert.Same(s, ScenarioCatalog.Find(s.Name.ToUpperInvariant())));
        Assert.Null(ScenarioCatalog.Find("nonsense"));
        Assert.Equal(
            ["legit-copy", "legit-extract", "legit-session"],
            ScenarioCatalog.All.Where(s => s.IsLegitimate).Select(s => s.Name).Order());
        Assert.Equal(
            ["full-encryption", "high-rate-modification", "partial-encryption", "rename-only", "slow-encryption"],
            ScenarioCatalog.All.Where(s => !s.IsLegitimate).Select(s => s.Name).Order());
    }

    [Fact]
    public void TheGeneratedFiles_AreTheSameForTheSameSeed_ForEveryType()
    {
        var first = SimulationSupport.Snapshot(SimulationSupport.NewSandbox(_temp, files: 40, seed: 7));
        using var other = new TempDirectory();
        var second = SimulationSupport.Snapshot(SimulationSupport.NewSandbox(other, files: 40, seed: 7));

        Assert.Equal(first.Keys.Order(), second.Keys.Order());
        Assert.All(first, file => Assert.Equal(file.Value, second[file.Key]));
    }

    [Fact]
    public void TheCoverageMix_HasEightTextFiles_FiveDocuments_FourPdfs_AndThreeImages_InEveryTwenty()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 40);

        Assert.Equal(16, sandbox.Files.ListedPathsOf(TestFileType.Text).Count);
        Assert.Equal(10, sandbox.Files.ListedPathsOf(TestFileType.Office).Count);
        Assert.Equal(8, sandbox.Files.ListedPathsOf(TestFileType.Pdf).Count);
        Assert.Equal(6, sandbox.Files.ListedPathsOf(TestFileType.Image).Count);
    }

    // The entropy of the generated files, as a fact about the experiment's inputs: text is low, and the compressed formats
    // start high, which leaves an entropy indicator little room to see an encryption of them.
    [Fact]
    public void TheGeneratedFiles_HaveTheEntropyOfTheirType()
    {
        var snapshot = SimulationSupport.Snapshot(SimulationSupport.NewSandbox(_temp, files: 40));

        Assert.All(snapshot, file =>
        {
            var entropy = SimulationSupport.Entropy(file.Value);
            if (TypeOf(file.Key) == TestFileType.Text)
            {
                Assert.InRange(entropy, 3.5, 5.0);
            }
            else
            {
                Assert.True(entropy > 7.0, $"{file.Key}: {entropy:0.00}");
            }
        });
    }

    [Fact]
    public void TheGeneratedFiles_AreValidForTheirType()
    {
        var snapshot = SimulationSupport.Snapshot(SimulationSupport.NewSandbox(_temp, files: 40));

        Assert.All(snapshot.Where(f => TypeOf(f.Key) == TestFileType.Office), f => Assert.NotEmpty(DocxBuilder.ReadParagraphs(f.Value)));
        Assert.All(snapshot.Where(f => TypeOf(f.Key) == TestFileType.Pdf), f => Assert.Equal("%PDF-"u8.ToArray(), f.Value.Take(5)));
        Assert.All(snapshot.Where(f => TypeOf(f.Key) == TestFileType.Image), f => Assert.Equal([0xFF, 0xD8, 0xFF], f.Value.Take(3)));
    }

    // ---- attacks

    [Fact]
    public async Task FullEncryption_OverwritesEveryFileWithRandomBytes_OfTheSameLength()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "full-encryption");

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.Equal(before.Keys.Order(), after.Keys.Order()); // no renames unless asked
        Assert.All(after, file =>
        {
            Assert.Equal(before[file.Key].Length, file.Value.Length);
            Assert.True(SimulationSupport.Entropy(file.Value) > 7.9, file.Key);
            Assert.NotEqual(before[file.Key], file.Value);
        });
        Assert.Equal(30, sandbox.Log.Read().Count(a => a.Action == "Overwritten"));
        Assert.All(sandbox.Log.Read(), a => Assert.Equal("full-encryption", a.Scenario));
    }

    [Fact]
    public async Task FullEncryption_WithASuffix_RenamesEachFile_AndKeepsTheListCurrent()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Suffix = ".locked" });

        var names = SimulationSupport.Snapshot(sandbox).Keys;
        Assert.Equal(30, names.Count);
        Assert.All(names, name => Assert.EndsWith(".locked", name));
        Assert.All(sandbox.Files.ListedPaths, path => Assert.EndsWith(".locked", path));
        Assert.Equal(30, sandbox.Log.Read().Count(a => a.Action == "Renamed"));
    }

    [Fact]
    public async Task TheNote_IsLeftInEachAttackedDirectory_AndSaysItIsASimulation()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { DropNote = true });

        var notes = Directory.EnumerateFiles(sandbox.TestFilesDirectory, SimulationContext.NoteFileName, SearchOption.AllDirectories).ToList();
        Assert.Equal(2, notes.Count); // documents and pictures
        Assert.All(notes, note => Assert.Contains("SIMULATION", File.ReadAllText(note)));
        Assert.Equal("HOW_TO_DECRYPT.txt", SimulationContext.NoteFileName);
    }

    [Fact]
    public async Task WithoutTheNoteOption_NoNoteIsLeft()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        await SimulationSupport.RunAsync(sandbox, "full-encryption");

        Assert.Empty(Directory.EnumerateFiles(sandbox.TestFilesDirectory, SimulationContext.NoteFileName, SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PartialEncryption_Head_OverwritesOnlyTheFirstPartOfEachFile()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "partial-encryption", SimulationSupport.NoDelay() with { Portion = 0.5, Mode = PartialMode.Head });

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.All(after, file =>
        {
            var half = before[file.Key].Length / 2;
            Assert.Equal(before[file.Key].AsSpan(half).ToArray(), file.Value.AsSpan(half).ToArray()); // the rest is untouched
            Assert.True(SimulationSupport.Entropy(file.Value.AsSpan(0, half)) > 7.5, file.Key); // the first half looks encrypted
        });

        // A text file is only partly random afterwards. A compressed file was almost random already, so it hardly changes.
        Assert.All(after.Where(f => TypeOf(f.Key) == TestFileType.Text), f => Assert.InRange(SimulationSupport.Entropy(f.Value), 5.5, 7.5));
    }

    [Fact]
    public async Task PartialEncryption_Intermittent_OverwritesBlocksSpreadThroughTheFile()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "partial-encryption", SimulationSupport.NoDelay() with { Portion = 0.5, Mode = PartialMode.Intermittent });

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.All(after, file =>
        {
            Assert.Equal(before[file.Key].AsSpan(0, 1024).ToArray(), file.Value.AsSpan(0, 1024).ToArray()); // block 0 is kept
            Assert.True(SimulationSupport.Entropy(file.Value.AsSpan(1024, 1024)) > 7.5, file.Key); // block 1 is overwritten
        });
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    public async Task PartialEncryption_RefusesAPortionOutsideZeroToOne(double portion)
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SimulationSupport.RunAsync(sandbox, "partial-encryption", SimulationSupport.NoDelay() with { Portion = portion }));
    }

    [Fact]
    public async Task HighRateModification_ChangesTheContent_ButKeepsEachFileValidForItsType_AndNeverMakesItRandom()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "high-rate-modification");

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.Equal(before.Keys.Order(), after.Keys.Order()); // no renames
        Assert.All(after, file =>
        {
            Assert.NotEqual(before[file.Key], file.Value);
            var entropy = SimulationSupport.Entropy(file.Value);
            switch (TypeOf(file.Key))
            {
                case TestFileType.Text:
                    Assert.True(entropy < 5.0, file.Key);
                    break;
                case TestFileType.Office:
                    Assert.NotEmpty(DocxBuilder.ReadParagraphs(file.Value));
                    break;
                case TestFileType.Pdf:
                    Assert.Equal("%PDF-"u8.ToArray(), file.Value.Take(5));
                    break;
                default:
                    Assert.Equal([0xFF, 0xD8], file.Value.Take(2));
                    break;
            }
        });
    }

    [Fact]
    public async Task RenameOnly_AddsTheSuffix_AndLeavesTheContentAlone()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "rename-only");

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.Equal(before.Count, after.Count);
        Assert.All(before, file => Assert.Equal(file.Value, after[file.Key + ".locked"]));
        Assert.Equal(30, sandbox.Log.Read().Count(a => a.Action == "Renamed"));
        Assert.DoesNotContain(sandbox.Log.Read(), a => a.Action == "Overwritten");
    }

    [Fact]
    public async Task RenameOnly_UsesTheSuffixThatWasGiven()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 10);

        await SimulationSupport.RunAsync(sandbox, "rename-only", SimulationSupport.NoDelay() with { Suffix = ".wncry" });

        Assert.All(SimulationSupport.Snapshot(sandbox).Keys, name => Assert.EndsWith(".wncry", name));
    }

    [Fact]
    public async Task TheNumberOfFiles_CanBeLimited_AndTheFilesAreAlwaysTheSameOnes()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Files = 4 });

        var changed = SimulationSupport.Snapshot(sandbox).Where(f => !before[f.Key].SequenceEqual(f.Value)).Select(f => f.Key).Order().ToList();
        Assert.Equal(before.Keys.Order().Take(4), changed);
    }

    [Fact]
    public async Task TheCanaryFiles_AreAttackedFirst_OnlyWhenAsked()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 10);
        var canary = _temp.CreateFile(@"sandbox\testfiles\Important-Notes.txt", "canary text");
        var other = _temp.CreateFile(@"sandbox\testfiles\Meeting-Notes.txt", "other canary text");

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Files = 3 });
        Assert.Equal("canary text", File.ReadAllText(canary));
        Assert.Equal("other canary text", File.ReadAllText(other));

        var actionsBefore = sandbox.Log.Read().Count;

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Files = 3, HitCanaries = true });
        Assert.NotEqual("canary text", File.ReadAllText(canary));
        Assert.NotEqual("other canary text", File.ReadAllText(other));
        var attacked = sandbox.Log.Read().Skip(actionsBefore).Where(a => a.Action == "Overwritten").Select(a => Path.GetFileName(a.Path)).ToList();
        Assert.Equal(["Important-Notes.txt", "Meeting-Notes.txt"], attacked.Take(2).Order());
    }

    [Fact]
    public async Task SlowEncryption_WaitsAfterEachFile()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var options = new ScenarioOptions { Files = 3, Delay = TimeSpan.FromMilliseconds(200) };

        var watch = Stopwatch.StartNew();
        await SimulationSupport.RunAsync(sandbox, "slow-encryption", options);
        watch.Stop();

        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(550), $"took only {watch.Elapsed}");
        Assert.Equal(3, sandbox.Log.Read().Count(a => a.Action == "Overwritten"));
    }

    [Fact]
    public async Task SlowEncryption_ByDefault_WorksOnTwentyFiles()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);

        await SimulationSupport.RunAsync(sandbox, "slow-encryption", new ScenarioOptions { Delay = TimeSpan.Zero });

        Assert.Equal(20, sandbox.Log.Read().Count(a => a.Action == "Overwritten"));
    }

    [Fact]
    public async Task ARunningScenario_CanBeCancelled_AndTheListIsStillSaved()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sandbox.RunAsync(ScenarioCatalog.Find("slow-encryption")!, new ScenarioOptions { Delay = TimeSpan.FromSeconds(5) }, cancellation.Token));

        Assert.Equal(1, sandbox.Log.Read().Count(a => a.Action == "Overwritten"));
        Assert.Equal(30, Sandbox.Open(sandbox.Location.Root).Files.ListedPaths.Count);
    }

    // ---- ordinary user activity

    [Fact]
    public async Task LegitimateSession_EditsText_EditsAndSavesDocuments_AndRenamesFiles_WithoutMakingAnythingRandom()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "legit-session");

        var after = SimulationSupport.Snapshot(sandbox);
        var actions = sandbox.Log.Read();
        Assert.Equal(before.Count, after.Count); // nothing was lost, nothing was left behind
        Assert.DoesNotContain(after.Keys, name => name.EndsWith(".tmp"));
        Assert.Equal(3, after.Keys.Count(name => name.Contains("-final")));
        Assert.Equal(3, actions.Count(a => a is { Action: "Overwritten", FileType: TestFileType.Text }));
        Assert.Equal(3, actions.Count(a => a is { Action: "Overwritten", FileType: TestFileType.Office }));
        Assert.Equal(3, actions.Count(a => a.Action == "Renamed" && a.Path.EndsWith(".docx.tmp"))); // saved through a temporary file

        // Text stays text, and a document stays a valid document whose paragraphs only grew, although every byte of it was written again.
        Assert.All(after.Where(f => TypeOf(f.Key) == TestFileType.Text), f => Assert.True(SimulationSupport.Entropy(f.Value) < 5.0, f.Key));
        var edited = before.Where(f => TypeOf(f.Key) == TestFileType.Office && !f.Value.SequenceEqual(after[f.Key])).ToList();
        Assert.Equal(6, edited.Count);
        Assert.All(edited, f =>
        {
            Assert.Equal(DocxBuilder.ReadParagraphs(f.Value).Count + 1, DocxBuilder.ReadParagraphs(after[f.Key]).Count);
            Assert.True(SimulationSupport.Entropy(after[f.Key]) > 7.0);
        });
        Assert.All(after.Where(f => TypeOf(f.Key) is TestFileType.Pdf or TestFileType.Image && !f.Key.Contains("-final")), f => Assert.Equal(before[f.Key], f.Value));
    }

    [Fact]
    public async Task LegitimateSession_OnlyForOfficeFiles_TouchesOnlyDocuments()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 60);

        await SimulationSupport.RunAsync(sandbox, "legit-session", SimulationSupport.NoDelay() with { Types = TestFileType.Office });

        var actions = sandbox.Log.Read();
        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.Equal(TestFileType.Office, a.FileType));
        Assert.Equal(3, actions.Count(a => a.Action == "Renamed" && a.NewPath!.Contains("-final")));
    }

    [Fact]
    public async Task LegitimateCopy_MakesIdenticalCopiesInABackupDirectory()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 50);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "legit-copy");

        var after = SimulationSupport.Snapshot(sandbox);
        var copies = after.Where(f => f.Key.StartsWith("backup-copy", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(30, copies.Count);
        var originals = before.ToDictionary(f => Path.GetFileName(f.Key), f => f.Value);
        Assert.All(copies, copy => Assert.Equal(originals[Path.GetFileName(copy.Key)], copy.Value));
        Assert.All(before, file => Assert.Equal(file.Value, after[file.Key])); // the originals are untouched
    }

    [Fact]
    public async Task LegitimateExtraction_CreatesManySmallNewTextFiles()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "legit-extract");

        var after = SimulationSupport.Snapshot(sandbox);
        var created = after.Where(f => f.Key.StartsWith("extracted", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(120, created.Count);
        Assert.All(created, file => Assert.True(SimulationSupport.Entropy(file.Value) < 5.0));
        Assert.All(before, file => Assert.Equal(file.Value, after[file.Key]));
    }

    // ---- the selection of types

    [Theory]
    [InlineData(TestFileType.Text)]
    [InlineData(TestFileType.Office)]
    [InlineData(TestFileType.Pdf)]
    [InlineData(TestFileType.Image)]
    public async Task OnlyTheSelectedType_IsAttacked(TestFileType type)
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 40);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Types = type });

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.All(before, file => Assert.True((TypeOf(file.Key) != type) == file.Value.SequenceEqual(after[file.Key]), file.Key)); // only the selected type changed
        Assert.All(sandbox.Log.Read(), a => Assert.Equal(type, a.FileType));
    }

    [Fact]
    public async Task SeveralTypes_CanBeSelected_AndTheNumberOfFilesIsCountedAfterTheSelection()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 40);

        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Types = TestFileType.Pdf | TestFileType.Image, Files = 5 });

        var actions = sandbox.Log.Read().Where(a => a.Action == "Overwritten").ToList();
        Assert.Equal(5, actions.Count);
        Assert.All(actions, a => Assert.True(a.FileType is TestFileType.Pdf or TestFileType.Image));
    }

    [Fact]
    public async Task AFile_KeepsItsType_WhenItIsRenamed_AndTheTypesSurviveReopening()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 20);

        await SimulationSupport.RunAsync(sandbox, "rename-only", SimulationSupport.NoDelay() with { Types = TestFileType.Office });

        var reopened = Sandbox.Open(sandbox.Location.Root);
        var renamed = reopened.Files.ListedPathsOf(TestFileType.Office);
        Assert.Equal(5, renamed.Count);
        Assert.All(renamed, path => Assert.EndsWith(".docx.locked", path)); // a type is not guessed from the suffix
        Assert.All(sandbox.Log.Read().Where(a => a.Action == "Renamed"), a => Assert.Equal(TestFileType.Office, a.FileType));
    }

    // ---- reset

    [Fact]
    public async Task Reset_PutsBackTheSameFiles_RemovesWhatTheScenarioAdded_AndClearsTheLog()
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 40);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, "legit-extract");
        await SimulationSupport.RunAsync(sandbox, "full-encryption", SimulationSupport.NoDelay() with { Suffix = ".locked", DropNote = true });
        Assert.NotEmpty(sandbox.Log.Read());

        var untouched = sandbox.Reset();

        var after = SimulationSupport.Snapshot(sandbox);
        Assert.Equal(0, untouched);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, file => Assert.Equal(file.Value, after[file.Key]));
        Assert.False(Directory.Exists(_temp.Combine(@"sandbox\testfiles\extracted")));
        Assert.Empty(sandbox.Log.Read());
    }
}
