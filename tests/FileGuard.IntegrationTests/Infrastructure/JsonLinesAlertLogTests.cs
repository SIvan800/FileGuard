using System.Text.Json;
using FileGuard.Core.Models;
using FileGuard.Infrastructure.Alerts;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class JsonLinesAlertLogTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 20, 10, 30, 0, TimeSpan.FromHours(2));

    private static Alert SampleAlert(Severity severity = Severity.Warning, int files = 12) => new(
        Time,
        severity,
        new RiskAssessment(
            45,
            severity,
            [
                new IndicatorEvidence(IndicatorType.EntropyIncrease, files, 25, 25, $"Entropy increase on {files} files"),
                new IndicatorEvidence(IndicatorType.RansomNote, 1, 15, 15, "Ransom-note-like file name: 1 file"),
            ],
            [.. Enumerable.Range(1, files).Select(n => $@"C:\Docs\file{n}.docx")]));

    [Fact]
    public async Task EachAlert_IsOneLineOfJson_WithEverythingTheUserNeeds()
    {
        using var temp = new TempDirectory();
        var log = new JsonLinesAlertLog(temp.Combine("baseline"));

        await log.PublishAsync(SampleAlert());

        var line = Assert.Single(await File.ReadAllLinesAsync(log.Location));
        using var json = JsonDocument.Parse(line);
        var root = json.RootElement;
        Assert.Equal("Warning", root.GetProperty("severity").GetString());
        Assert.Equal(45, root.GetProperty("score").GetInt32());
        Assert.Equal(new DateTime(2026, 12, 20, 8, 30, 0, DateTimeKind.Utc), root.GetProperty("timeUtc").GetDateTime().ToUniversalTime());
        var indicator = root.GetProperty("indicators")[0];
        Assert.Equal("EntropyIncrease", indicator.GetProperty("type").GetString());
        Assert.Equal(12, indicator.GetProperty("distinctFiles").GetInt32());
        Assert.Equal(25, indicator.GetProperty("points").GetInt32());
        Assert.Equal(25, indicator.GetProperty("maxPoints").GetInt32());
        Assert.Contains("Entropy increase on 12 files", indicator.GetProperty("description").GetString());
    }

    [Fact]
    public async Task TheFileListIsComplete_NotShortenedLikeTheConsole()
    {
        using var temp = new TempDirectory();
        var log = new JsonLinesAlertLog(temp.Combine("baseline"));

        await log.PublishAsync(SampleAlert(files: 300));

        using var json = JsonDocument.Parse(Assert.Single(await File.ReadAllLinesAsync(log.Location)));
        var files = json.RootElement.GetProperty("affectedFiles");
        Assert.Equal(300, files.GetArrayLength());
        Assert.Equal(@"C:\Docs\file1.docx", files[0].GetString());
    }

    [Fact]
    public async Task AlertsAreAppended_NeverRewritten_AndTheDirectoryIsCreated()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine(@"not\yet\there");
        var log = new JsonLinesAlertLog(directory);

        await log.PublishAsync(SampleAlert(Severity.Info));
        await log.PublishAsync(SampleAlert(Severity.Critical));

        Assert.Equal(Path.Combine(directory, "alerts.jsonl"), log.Location);
        var lines = await File.ReadAllLinesAsync(log.Location);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"severity\":\"Info\"", lines[0]);
        Assert.Contains("\"severity\":\"Critical\"", lines[1]);
    }

    [Fact]
    public async Task ANewInstance_KeepsAddingToTheSameFile()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine("baseline");

        await new JsonLinesAlertLog(directory).PublishAsync(SampleAlert());
        await new JsonLinesAlertLog(directory).PublishAsync(SampleAlert());

        Assert.Equal(2, (await File.ReadAllLinesAsync(Path.Combine(directory, "alerts.jsonl"))).Length);
    }

    [Fact]
    public async Task AlertsPublishedAtTheSameTime_NeverMixTheirLines()
    {
        using var temp = new TempDirectory();
        var log = new JsonLinesAlertLog(temp.Combine("baseline"));

        await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => log.PublishAsync(SampleAlert(files: 40))));

        var lines = await File.ReadAllLinesAsync(log.Location);
        Assert.Equal(30, lines.Length);
        Assert.All(lines, line => JsonDocument.Parse(line).Dispose()); // every line is a complete JSON object
    }
}
