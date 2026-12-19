using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Services;

/// <summary>
/// The canary rules against an in-memory disk: where canaries are placed, what happens when something is already there,
/// and what a restore rewrites. No real directory is touched.
/// </summary>
public class CanaryServiceTests
{
    private const string Docs = @"C:\Docs";
    private const string Photos = @"D:\Photos";

    private static readonly string[] DefaultNames = ["Important-Notes.txt", "Meeting-Notes.txt"];

    private readonly FakeCanaryDisk _disk = new();
    private readonly CanaryService _service;

    public CanaryServiceTests()
    {
        _service = new CanaryService(_disk, _disk, new CanarySettings());
    }

    private static string Canary(string directory, string name) => Path.Combine(directory, name);

    private static BaselineEntry CanaryEntry(string path, string? sha = null) =>
        EntryOf(path, CanaryContent.Bytes.ToArray()) with { IsCanary = true, Sha256 = sha ?? CanaryContent.Sha256 };

    private static Baseline BaselineOf(params BaselineEntry[] entries) => new(TestData.Time1, [Docs], entries, []);

    // ---- planting

    [Fact]
    public async Task Plant_CreatesEveryConfiguredCanaryInEveryDirectory_WithTheCanaryText()
    {
        var planting = await _service.PlantAsync([Docs, Photos]);

        Assert.Empty(planting.Problems);
        Assert.Equal(4, planting.Created);
        Assert.Equal(0, planting.Kept);
        Assert.Equal(
            [Canary(Docs, DefaultNames[0]), Canary(Docs, DefaultNames[1]), Canary(Photos, DefaultNames[0]), Canary(Photos, DefaultNames[1])],
            planting.CanaryPaths);
        Assert.All(planting.CanaryPaths, path => Assert.Equal(CanaryContent.Bytes.ToArray(), _disk.ContentOf(path)));
        Assert.All(_disk.Writes, w => Assert.False(w.OverwriteExisting)); // a new canary can never replace a file
    }

    [Fact]
    public async Task Plant_KeepsAFileThatContainsExactlyTheCanaryText_AndCreatesOnlyTheMissingOnes()
    {
        _disk.Put(Canary(Docs, DefaultNames[0]), CanaryContent.Bytes);

        var planting = await _service.PlantAsync([Docs]);

        Assert.Empty(planting.Problems);
        Assert.Equal(1, planting.Created);
        Assert.Equal(1, planting.Kept);
        Assert.Equal([Canary(Docs, DefaultNames[1])], _disk.Writes.Select(w => w.Path)); // the existing one was not rewritten
        Assert.Equal(2, planting.CanaryPaths.Count);
    }

    [Fact]
    public async Task Plant_ReportsAFileWithACanaryNameAndOtherContent_AndWritesNothing()
    {
        var mine = Canary(Docs, DefaultNames[0]);
        _disk.Put(mine, "my own notes");

        var planting = await _service.PlantAsync([Docs, Photos]);

        var problem = Assert.Single(planting.Problems);
        Assert.Contains(mine, problem);
        Assert.Contains("never overwrites", problem);
        Assert.Contains("Canary:FileNames", problem);
        Assert.Empty(_disk.Writes); // not even the canaries that could have been created
        Assert.Equal("my own notes", System.Text.Encoding.UTF8.GetString(_disk.ContentOf(mine)));
    }

    [Fact]
    public async Task Plant_ReportsAllConflictsTogether()
    {
        _disk.Put(Canary(Docs, DefaultNames[0]), "mine");
        _disk.Put(Canary(Photos, DefaultNames[1]), "also mine");

        var planting = await _service.PlantAsync([Docs, Photos]);

        Assert.Equal(2, planting.Problems.Count);
        Assert.Empty(_disk.Writes);
    }

    [Fact]
    public async Task Plant_ReportsADirectoryWithACanaryName()
    {
        _disk.MakeDirectory(Canary(Docs, DefaultNames[0]));

        var planting = await _service.PlantAsync([Docs]);

        var problem = Assert.Single(planting.Problems);
        Assert.Contains("is a directory", problem);
        Assert.Empty(_disk.Writes);
    }

    [Theory]
    [InlineData(FileReadStatus.Locked)]
    [InlineData(FileReadStatus.Unstable)]
    [InlineData(FileReadStatus.AccessDenied)]
    [InlineData(FileReadStatus.Failed)]
    public async Task Plant_ReportsAFileItCannotCheck_InsteadOfGuessing(FileReadStatus status)
    {
        _disk.MakeUnreadable(Canary(Docs, DefaultNames[0]), status);

        var planting = await _service.PlantAsync([Docs]);

        var problem = Assert.Single(planting.Problems);
        Assert.Contains("could not check", problem);
        Assert.Empty(_disk.Writes);
    }

    [Fact]
    public async Task Plant_ReportsAWriteThatFails_AndStillCreatesTheOthers()
    {
        _disk.FailWritesTo(Canary(Docs, DefaultNames[0]));

        var planting = await _service.PlantAsync([Docs]);

        var problem = Assert.Single(planting.Problems);
        Assert.Contains("could not write the canary file", problem);
        Assert.Contains("The disk is full", problem);
        Assert.Equal(1, planting.Created);
        Assert.True(_disk.Exists(Canary(Docs, DefaultNames[1])));
    }

    [Fact]
    public async Task Plant_AppliesCaseInsensitiveNames_LikeWindows()
    {
        _disk.Put(Canary(Docs, "IMPORTANT-NOTES.TXT"), CanaryContent.Bytes);

        var planting = await _service.PlantAsync([Docs]);

        Assert.Empty(planting.Problems);
        Assert.Equal(1, planting.Kept);
    }

    [Fact]
    public async Task Plant_UsesTheConfiguredNames()
    {
        var service = new CanaryService(_disk, _disk, new CanarySettings { FileNames = ["Budget-Draft.txt"] });

        var planting = await service.PlantAsync([Docs]);

        Assert.Equal([Canary(Docs, "Budget-Draft.txt")], planting.CanaryPaths);
        Assert.Equal(1, planting.Created);
    }

    [Fact]
    public async Task Plant_NormalisesTheDirectory_SoTheCanaryPathMatchesWhatTheFileListerReports()
    {
        var planting = await _service.PlantAsync([@"C:\Docs\"]);

        Assert.Equal(Canary(Docs, DefaultNames[0]), planting.CanaryPaths[0]);
    }

    [Fact]
    public async Task Plant_PlacesCanariesOnlyInTheGivenDirectories_NotBelowThem()
    {
        await _service.PlantAsync([Docs]);

        Assert.All(_disk.Writes, w => Assert.Equal(Docs, Path.GetDirectoryName(w.Path)));
    }

    // ---- restoring

    [Fact]
    public async Task Restore_RewritesAMissingCanary_WithoutOverwriting()
    {
        var path = Canary(Docs, DefaultNames[0]);

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(path)));

        Assert.Empty(restoration.Problems);
        Assert.Equal([path], restoration.Restored);
        Assert.Equal(CanaryContent.Bytes.ToArray(), _disk.ContentOf(path));
        Assert.False(Assert.Single(_disk.Writes).OverwriteExisting);
    }

    [Fact]
    public async Task Restore_RewritesAChangedCanary_AllowingTheOverwrite()
    {
        var path = Canary(Docs, DefaultNames[0]);
        _disk.Put(path, RandomBytes(3000)); // "encrypted"

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(path)));

        Assert.Equal([path], restoration.Restored);
        Assert.Equal(CanaryContent.Bytes.ToArray(), _disk.ContentOf(path));
        Assert.True(Assert.Single(_disk.Writes).OverwriteExisting);
    }

    [Fact]
    public async Task Restore_LeavesAnIntactCanaryAlone()
    {
        var path = Canary(Docs, DefaultNames[0]);
        _disk.Put(path, CanaryContent.Bytes);

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(path)));

        Assert.Empty(restoration.Restored);
        Assert.Equal(1, restoration.Intact);
        Assert.Empty(_disk.Writes);
    }

    [Fact]
    public async Task Restore_WritesOnlyEntriesThatTheBaselineFlagsAsCanaries()
    {
        var canary = Canary(Docs, DefaultNames[0]);
        var ordinary = Canary(Docs, "report.docx");
        var notFlagged = EntryOf(Canary(Docs, DefaultNames[1]), CanaryContent.Bytes.ToArray()); // same name, but the baseline does not call it a canary

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(canary), EntryOf(ordinary, TextBytes(2000)), notFlagged));

        Assert.Equal([canary], restoration.Restored);
        Assert.Equal([canary], _disk.Writes.Select(w => w.Path));
        Assert.False(_disk.Exists(ordinary));
        Assert.False(_disk.Exists(notFlagged.Path));
    }

    [Fact]
    public async Task Restore_RefusesACanaryRecordedWithOtherText_BecauseTheResultWouldStillDifferFromTheBaseline()
    {
        var path = Canary(Docs, DefaultNames[0]);

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(path, sha: "0123abcd")));

        var problem = Assert.Single(restoration.Problems);
        Assert.Contains("--rebaseline", problem);
        Assert.Empty(_disk.Writes);
    }

    [Fact]
    public async Task Restore_ReportsAFileItCannotCheck_AndAnUnwritableOne()
    {
        var locked = Canary(Docs, DefaultNames[0]);
        var failing = Canary(Docs, DefaultNames[1]);
        _disk.MakeUnreadable(locked, FileReadStatus.Locked);
        _disk.FailWritesTo(failing);

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(locked), CanaryEntry(failing)));

        Assert.Equal(2, restoration.Problems.Count);
        Assert.Contains(restoration.Problems, p => p.Contains(locked) && p.Contains("did not restore"));
        Assert.Contains(restoration.Problems, p => p.Contains(failing) && p.Contains("could not write"));
        Assert.Empty(restoration.Restored);
    }

    [Fact]
    public async Task Restore_ReportsACanaryThatIsNowADirectory()
    {
        var path = Canary(Docs, DefaultNames[0]);
        _disk.MakeDirectory(path);

        var restoration = await _service.RestoreAsync(BaselineOf(CanaryEntry(path)));

        Assert.Contains("is now a directory", Assert.Single(restoration.Problems));
        Assert.Empty(_disk.Writes);
    }

    [Fact]
    public async Task Restore_WithNoCanariesInTheBaseline_DoesNothing()
    {
        var restoration = await _service.RestoreAsync(BaselineOf(EntryOf(Canary(Docs, "a.txt"), TextBytes(2000))));

        Assert.Empty(restoration.Restored);
        Assert.Equal(0, restoration.Intact);
        Assert.Empty(restoration.Problems);
    }
}
