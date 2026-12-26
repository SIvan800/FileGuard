using System.Text;
using FileGuard.Core.Models;

namespace FileGuard.Cli.Ui;

/// <summary>
/// The text shown when the user presses S while FileGuard is running: the risk score right now, its severity, and the evidence behind it.
/// It is kept apart from the key listener so the wording can be tested without a console. It says "suspicious file activity" and never
/// "ransomware", like the alerts: the score grades evidence, it does not identify a cause.
/// </summary>
public static class StatusReport
{
    /// <summary>
    /// Formats the assessment. The window is only named in the text, so the user knows how far back the evidence reaches.
    /// </summary>
    public static string Format(RiskAssessment assessment, TimeSpan window)
    {
        var text = new StringBuilder();
        var minutes = (int)Math.Round(window.TotalMinutes);

        if (assessment.Score == 0)
        {
            text.Append($"Risk score now: 0 of 100. No suspicious file activity in the last {minutes} minutes.");
            return text.ToString();
        }

        var level = assessment.Severity is { } severity ? severity.ToString() : "below the alert level";
        text.AppendLine($"Risk score now: {assessment.Score} of 100 ({level}), counting the last {minutes} minutes.");

        foreach (var indicator in assessment.Indicators)
        {
            text.AppendLine($"  * {indicator.Description}: +{indicator.Points} of {indicator.MaxPoints}");
        }

        if (assessment.AffectedFiles.Count > 0)
        {
            text.Append($"  Affected files: {assessment.AffectedFiles.Count}");
        }

        return text.ToString().TrimEnd();
    }
}
