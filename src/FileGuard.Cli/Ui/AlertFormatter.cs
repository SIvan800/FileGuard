using System.Text;
using FileGuard.Core.Models;

namespace FileGuard.Cli.Ui;

/// <summary>
/// Turns an alert into the text block the user sees on the console, and says which color the block gets. It is kept apart from the code that
/// writes to the console so the wording can be tested without a console. The block names the severity, gives the risk score out of 100,
/// lists the evidence with the points each type earned out of the most it can earn, and lists the affected files, at most a given number,
/// followed by "and N more" because the alert log always has the complete list.
/// The wording is deliberately "suspicious file activity" and never "ransomware": the score grades evidence, it does not identify a cause.
/// </summary>
public static class AlertFormatter
{
    private const string Line = "============================================================";

    public static string Format(Alert alert, int filesShown)
    {
        var assessment = alert.Assessment;
        var text = new StringBuilder();

        text.AppendLine(Line);
        text.AppendLine($" [{alert.Severity.ToString().ToUpperInvariant()}] Suspicious file activity");
        text.AppendLine($" Risk score {assessment.Score} of 100, at {alert.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        text.AppendLine(" Evidence:");

        foreach (var indicator in assessment.Indicators)
        {
            text.AppendLine($"   * {indicator.Description}: +{indicator.Points} of {indicator.MaxPoints}");
        }

        var files = assessment.AffectedFiles;
        if (files.Count > 0)
        {
            text.AppendLine($" Affected files ({files.Count}):");

            foreach (var file in files.Take(filesShown))
            {
                text.AppendLine($"   {file}");
            }

            if (files.Count > filesShown)
            {
                text.AppendLine($"   ... and {files.Count - filesShown} more (the full list is in the alert log)");
            }
        }

        text.Append(Line);
        return text.ToString();
    }

    /// <summary>
    /// Info is cyan, Warning is yellow and Critical is red.
    /// </summary>
    public static ConsoleColor ColorOf(Severity severity) => severity switch
    {
        Severity.Info => ConsoleColor.Cyan,
        Severity.Warning => ConsoleColor.Yellow,
        _ => ConsoleColor.Red,
    };
}
