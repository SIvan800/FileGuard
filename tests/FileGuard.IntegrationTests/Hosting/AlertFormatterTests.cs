using FileGuard.Cli.Ui;
using FileGuard.Core.Models;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// What the user reads on the console when an alert arrives: the wording, the list of files and the color of each severity.
/// </summary>
public class AlertFormatterTests
{
    private static Alert AlertWith(Severity severity, int files, params IndicatorEvidence[] indicators) => new(
        new DateTimeOffset(2026, 12, 20, 10, 30, 0, TimeSpan.Zero),
        severity,
        new RiskAssessment(
            indicators.Sum(i => i.Points),
            severity,
            indicators,
            [.. Enumerable.Range(1, files).Select(n => $@"C:\Docs\file{n:00}.docx")]));

    private static readonly IndicatorEvidence Entropy = new(IndicatorType.EntropyIncrease, 12, 25, 25, "Entropy increase on 12 files");
    private static readonly IndicatorEvidence WeakNote = new(IndicatorType.RansomNote, 1, 15, 15, "Ransom-note-like file name on 1 file");

    [Fact]
    public void Block_NamesTheSeverity_TheScore_AndTheEvidence()
    {
        var text = AlertFormatter.Format(AlertWith(Severity.Critical, 3, Entropy), filesShown: 10);

        Assert.Contains("[CRITICAL] Suspicious file activity", text);
        Assert.Contains("Risk score 25 of 100", text);
        Assert.Contains("   * Entropy increase on 12 files: +25 of 25", text);
    }

    [Fact]
    public void Wording_NeverClaimsThatRansomwareWasFound()
    {
        foreach (var severity in Enum.GetValues<Severity>())
        {
            var text = AlertFormatter.Format(AlertWith(severity, 2, Entropy), 10);

            Assert.DoesNotContain("ransomware", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void EveryIndicator_ShowsThePointsItEarned_OutOfTheMostItCanEarn()
    {
        var partial = new IndicatorEvidence(IndicatorType.SuspiciousSuffix, 1, 7, 20, "Suspicious suffix on 1 file");

        var text = AlertFormatter.Format(AlertWith(Severity.Info, 1, Entropy, partial, WeakNote), 10);

        Assert.Contains("   * Entropy increase on 12 files: +25 of 25", text);
        Assert.Contains("   * Suspicious suffix on 1 file: +7 of 20", text);
        Assert.Contains("   * Ransom-note-like file name on 1 file: +15 of 15", text);
        Assert.Contains("Risk score 47 of 100", text);
    }

    [Fact]
    public void OnlyTheFirstFilesAreListed_FollowedByTheNumberOfTheOthers()
    {
        var text = AlertFormatter.Format(AlertWith(Severity.Warning, 25, Entropy), filesShown: 10);

        Assert.Contains("Affected files (25):", text);
        Assert.Contains(@"C:\Docs\file01.docx", text);
        Assert.Contains(@"C:\Docs\file10.docx", text);
        Assert.DoesNotContain(@"C:\Docs\file11.docx", text);
        Assert.Contains("... and 15 more (the full list is in the alert log)", text);
    }

    [Fact]
    public void WhenAllFilesFit_NoMoreLineIsShown()
    {
        var text = AlertFormatter.Format(AlertWith(Severity.Warning, 10, Entropy), filesShown: 10);

        Assert.DoesNotContain("more", text);
        Assert.Contains(@"C:\Docs\file10.docx", text);
    }

    [Fact]
    public void AnAlertWithoutFiles_HasNoFileSection()
    {
        var rate = new IndicatorEvidence(IndicatorType.ChangeRate, 412, 20, 20, "Change rate: 412 files in 10 s (limit 50)");

        var text = AlertFormatter.Format(AlertWith(Severity.Info, 0, rate), 10);

        Assert.DoesNotContain("Affected files", text);
        Assert.Contains("Change rate: 412 files in 10 s (limit 50): +20 of 20", text);
    }

    [Theory]
    [InlineData(Severity.Info, ConsoleColor.Cyan)]
    [InlineData(Severity.Warning, ConsoleColor.Yellow)]
    [InlineData(Severity.Critical, ConsoleColor.Red)]
    public void EachSeverity_HasItsOwnColor(Severity severity, ConsoleColor color)
    {
        Assert.Equal(color, AlertFormatter.ColorOf(severity));
    }

    [Fact]
    public async Task ConsoleSink_WritesTheWholeBlock_ToItsOutput()
    {
        var output = new StringWriter();
        var sink = new ConsoleAlertSink(output, filesShown: 2);

        await sink.PublishAsync(AlertWith(Severity.Warning, 3, Entropy));

        var written = output.ToString();
        Assert.Contains("[WARNING] Suspicious file activity", written);
        Assert.Contains("... and 1 more", written);
    }
}
