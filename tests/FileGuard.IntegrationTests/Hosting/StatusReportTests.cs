using FileGuard.Cli.Ui;
using FileGuard.Core.Models;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// What the user reads after pressing S: the score now, its severity and the evidence behind it.
/// </summary>
public class StatusReportTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    [Fact]
    public void NoEvidence_SaysSo()
    {
        var text = StatusReport.Format(RiskAssessment.Empty, Window);

        Assert.Equal("Risk score now: 0 of 100. No suspicious file activity in the last 5 minutes.", text);
    }

    [Fact]
    public void WithEvidence_ShowsTheScoreTheSeverityAndEachIndicator()
    {
        var indicator = new IndicatorEvidence(IndicatorType.SuspiciousSuffix, 1, 20, 20, "Suspicious suffix on 1 file");
        var assessment = new RiskAssessment(20, Severity.Info, [indicator], [@"C:\Docs\a.docx.wncry"]);

        var text = StatusReport.Format(assessment, Window);

        Assert.Contains("Risk score now: 20 of 100 (Info), counting the last 5 minutes.", text);
        Assert.Contains("* Suspicious suffix on 1 file: +20 of 20", text);
        Assert.Contains("Affected files: 1", text);
    }

    [Fact]
    public void AScoreBelowInfo_IsNamedAsBelowTheAlertLevel()
    {
        var indicator = new IndicatorEvidence(IndicatorType.EntropyIncrease, 1, 4, 20, "Entropy increase on 1 file");
        var assessment = new RiskAssessment(4, null, [indicator], [@"C:\Docs\a.docx"]);

        Assert.Contains("(below the alert level)", StatusReport.Format(assessment, Window));
    }
}
