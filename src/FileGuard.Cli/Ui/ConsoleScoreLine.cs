using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Cli.Ui;

/// <summary>
/// The one-line notice that the risk score moved without a new alert, for example "Risk score: 20 -> 40 of 100 (Info)". An alert block is shown
/// only when the severity rises; this line fills the gap, so the user sees the score grow (or fall as evidence ages out) inside the same severity.
/// It is colored like the alert of the same severity, and plain when the output is not the real console (a test). Like ConsoleAlertSink it
/// is the only place that knows what the line looks like; Core only says that the score changed.
/// </summary>
public sealed class ConsoleScoreLine(TextWriter output) : IScoreObserver
{
    public void ScoreChanged(int previousScore, int newScore, Severity? severity)
    {
        var level = severity is { } known ? known.ToString() : "below the alert level";
        var text = $"Risk score: {previousScore} -> {newScore} of 100 ({level})";

        lock (output)
        {
            if (severity is { } color && ReferenceEquals(output, Console.Out))
            {
                Console.ForegroundColor = AlertFormatter.ColorOf(color);
                try
                {
                    output.WriteLine(text);
                }
                finally
                {
                    Console.ResetColor();
                }
            }
            else
            {
                output.WriteLine(text);
            }
        }
    }
}
