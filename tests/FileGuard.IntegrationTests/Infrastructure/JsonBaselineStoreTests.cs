using FileGuard.Core.Models;
using FileGuard.Infrastructure.Persistence;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class JsonBaselineStoreTests
{
    private static Baseline SampleBaseline() => new(
        new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc),
        [@"C:\Docs", @"D:\Photos"],
        [
            new BaselineEntry(@"C:\Docs\report.docx", ".docx", 1234, new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc),
                FileReadStatus.Success, "abc123", 4.25),
            new BaselineEntry(@"C:\Docs\busy.db", ".db", 99, new DateTime(2026, 11, 30, 7, 0, 0, DateTimeKind.Utc),
                FileReadStatus.Locked, null, null),
            new BaselineEntry(@"C:\Docs\README", "", 0, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
                FileReadStatus.Success, "e3b0", 0),
        ],
        [new UnreadableDirectory(@"C:\Docs\secret", "Access denied")]);

    [Fact]
    public async Task Load_WhenNothingWasSaved_ReturnsNull()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));

        Assert.Null(await store.LoadAsync());
    }

    [Fact]
    public async Task SavedBaseline_IsLoadedBackExactly()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));
        var original = SampleBaseline();

        await store.SaveAsync(original);
        var loaded = await store.LoadAsync();

        Assert.NotNull(loaded);
        Assert.Equal(original.CreatedUtc, loaded.CreatedUtc);
        Assert.Equal(original.MonitoredDirectories, loaded.MonitoredDirectories);
        Assert.Equal(original.Entries, loaded.Entries);
        Assert.Equal(original.UnreadableDirectories, loaded.UnreadableDirectories);
    }

    [Fact]
    public async Task Save_CreatesTheBaselineDirectory_AndNamesTheFileBaselineJson()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.Combine(@"not\yet\there");
        var store = new JsonBaselineStore(baselineDirectory);

        await store.SaveAsync(SampleBaseline());

        Assert.Equal(Path.Combine(baselineDirectory, "baseline.json"), store.Location);
        Assert.True(File.Exists(store.Location));
    }

    [Fact]
    public async Task SavedFile_IsReadableJson_WithTheVersionAndTextualStatuses()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));

        await store.SaveAsync(SampleBaseline());

        var json = await File.ReadAllTextAsync(store.Location);
        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"readStatus\": \"Locked\"", json);
        Assert.Contains("\"sha256\": \"abc123\"", json);
        Assert.Contains(Environment.NewLine, json); // indented, not one long line
    }

    [Fact]
    public async Task SavingAgain_ReplacesTheOldBaseline_AndLeavesNoTemporaryFile()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.Combine("baseline");
        var store = new JsonBaselineStore(baselineDirectory);
        await store.SaveAsync(SampleBaseline());

        var newer = SampleBaseline() with { Entries = [] };
        await store.SaveAsync(newer);

        var loaded = await store.LoadAsync();
        Assert.Empty(loaded!.Entries);
        Assert.Equal([store.Location], Directory.GetFiles(baselineDirectory));
    }

    [Fact]
    public async Task FailedSave_LeavesTheOldBaselineUntouched()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.Combine("baseline");
        var store = new JsonBaselineStore(baselineDirectory);
        await store.SaveAsync(SampleBaseline());
        var before = await File.ReadAllBytesAsync(store.Location);

        // Occupying the temporary file's name with a directory makes the write fail halfway through the save.
        Directory.CreateDirectory(store.Location + ".tmp");
        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveAsync(SampleBaseline() with { Entries = [] }));

        Assert.Equal(before, await File.ReadAllBytesAsync(store.Location));
    }

    [Theory]
    [InlineData("")]
    [InlineData("this is not json")]
    [InlineData("{ \"schemaVersion\": 1, \"entries\": [ { \"readStatus\": \"Bogus\" } ] }")]
    [InlineData("{ \"schemaVersion\": 1,")]
    public async Task DamagedFile_ThrowsInvalidData_ThatNamesTheFile(string content)
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.CreateDirectory("baseline");
        var store = new JsonBaselineStore(baselineDirectory);
        await File.WriteAllTextAsync(store.Location, content);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());

        Assert.Contains(store.Location, error.Message);
    }

    [Fact]
    public async Task FileFromAnotherVersion_IsRejected()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.CreateDirectory("baseline");
        var store = new JsonBaselineStore(baselineDirectory);
        await File.WriteAllTextAsync(store.Location, "{ \"schemaVersion\": 99 }");

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());

        Assert.Contains("version 99", error.Message);
    }
}
