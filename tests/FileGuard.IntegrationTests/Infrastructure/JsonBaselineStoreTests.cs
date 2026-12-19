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

    // A baseline.json exactly as the Week 3 version of FileGuard wrote it (captured from a real run; only the paths were shortened).
    // The suffix was then still called "extension", and that name must keep working so existing baselines load.
    private const string BaselineWrittenByWeek3 = """
        {
          "schemaVersion": 1,
          "createdUtc": "2026-12-15T20:08:00.7520496Z",
          "monitoredDirectories": [ "C:\\Docs" ],
          "entries": [
            {
              "path": "C:\\Docs\\README",
              "extension": "",
              "sizeBytes": 8,
              "lastWriteTimeUtc": "2026-12-15T20:08:00.3868344Z",
              "readStatus": "Success",
              "sha256": "fedde6b9be8a6404848f2c8f015b5c3adf44a8e645fd39d34e8da7a25f900a0b",
              "entropy": 2.75
            },
            {
              "path": "C:\\Docs\\report.docx",
              "extension": ".docx",
              "sizeBytes": 14,
              "lastWriteTimeUtc": "2026-12-15T20:08:00.3846164Z",
              "readStatus": "Success",
              "sha256": "48743f7250ba560ed8bb892338a1701b3427d18d63f40a6b5275a163e3e68fd3",
              "entropy": 3.2359263506290326
            }
          ],
          "unreadableDirectories": []
        }
        """;

    [Fact]
    public async Task BaselineWrittenByAnEarlierVersion_StillLoads_WithItsSuffixes()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.CreateDirectory("baseline");
        await File.WriteAllTextAsync(Path.Combine(baselineDirectory, "baseline.json"), BaselineWrittenByWeek3);

        var loaded = await new JsonBaselineStore(baselineDirectory).LoadAsync();

        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Entries.Count);
        Assert.Equal("", loaded.Entries[0].Suffix);
        Assert.Equal(".docx", loaded.Entries[1].Suffix);
        Assert.Equal(3.2359263506290326, loaded.Entries[1].Entropy);
    }

    [Fact]
    public async Task SavedFile_StillStoresTheSuffixUnderTheNameExtension()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));

        await store.SaveAsync(SampleBaseline());

        var json = await File.ReadAllTextAsync(store.Location);
        Assert.Contains("\"extension\": \".docx\"", json);
        Assert.DoesNotContain("\"suffix\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Extension\"", json); // the name is lowercase, as before, and not changed by the rename in the code
    }

    [Fact]
    public async Task SavedFile_HasExactlyTheFieldsOfTheEarlierFormat()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));
        await store.SaveAsync(SampleBaseline());

        using var saved = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(store.Location));
        using var earlier = System.Text.Json.JsonDocument.Parse(BaselineWrittenByWeek3);

        static string[] Names(System.Text.Json.JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

        Assert.Equal(Names(earlier.RootElement), Names(saved.RootElement));
        Assert.Equal(
            Names(earlier.RootElement.GetProperty("entries")[0]),
            Names(saved.RootElement.GetProperty("entries")[0]));
    }

    [Fact]
    public async Task BaselineWrittenBeforeCanaries_LoadsWithNoEntryFlaggedAsACanary()
    {
        using var temp = new TempDirectory();
        var baselineDirectory = temp.CreateDirectory("baseline");
        await File.WriteAllTextAsync(Path.Combine(baselineDirectory, "baseline.json"), BaselineWrittenByWeek3);

        var loaded = await new JsonBaselineStore(baselineDirectory).LoadAsync();

        Assert.All(loaded!.Entries, e => Assert.False(e.IsCanary));
    }

    [Fact]
    public async Task CanaryFlag_IsWrittenOnlyForCanaries_AndIsLoadedBack()
    {
        using var temp = new TempDirectory();
        var store = new JsonBaselineStore(temp.Combine("baseline"));
        var sample = SampleBaseline();
        var canary = new BaselineEntry(@"C:\Docs\Important-Notes.txt", ".txt", 2000, new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc),
            FileReadStatus.Success, "feed", 4.1, IsCanary: true);
        var baseline = sample with { Entries = [.. sample.Entries, canary] };

        await store.SaveAsync(baseline);

        var json = await File.ReadAllTextAsync(store.Location);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"isCanary\": true")); // only the canary carries the field
        Assert.DoesNotContain("\"isCanary\": false", json);
        var loaded = await store.LoadAsync();
        Assert.Equal(baseline.Entries, loaded!.Entries);
        Assert.Equal([canary.Path], loaded.Entries.Where(e => e.IsCanary).Select(e => e.Path));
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
