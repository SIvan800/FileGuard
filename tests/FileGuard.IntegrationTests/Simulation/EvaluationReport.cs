using System.Globalization;
using Xunit.Abstractions;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// Records what an experiment measured, in two places: a line in the test output, and a line in simulation-results.csv next to the test
/// assembly, which collects every experiment of every run so that results can be opened in a spreadsheet and compared over time and over
/// changes to the weights and thresholds. Recording is all it does; nothing is judged.
/// </summary>
internal static class EvaluationReport
{
    private const string Header = "utc_time,scenario,types,files_hit,actions,alerts,first_severity,first_score,files_hit_at_first_alert,highest_severity,highest_score,indicators";
    private static readonly object Gate = new();

    public static string FilePath { get; } = Path.Combine(AppContext.BaseDirectory, "simulation-results.csv");

    public static void Record(ITestOutputHelper output, Outcome outcome)
    {
        var first = outcome.First;
        var filesAtFirst = first is null ? string.Empty : outcome.FilesHitUpTo(first.Time).ToString(CultureInfo.InvariantCulture);
        var indicators = string.Join(';', outcome.Indicators);

        output.WriteLine(
            $"{outcome.Scenario,-24} {outcome.Types,-18} files hit {outcome.FilesHit,3} | alerts {outcome.Alerts.Count,2} | " +
            $"first: {(first is null ? "none" : $"{first.Severity} (score {first.Assessment.Score}) after {filesAtFirst} files hit")} | " +
            $"highest: {outcome.Highest?.ToString() ?? "none"} (score {outcome.HighestScore}) | indicators: {(indicators.Length == 0 ? "none" : indicators)}");

        var line = string.Join(',',
            DateTimeOffset.UtcNow.ToString("u", CultureInfo.InvariantCulture),
            outcome.Scenario,
            outcome.Types.Replace(',', '+'),
            outcome.FilesHit,
            outcome.Actions.Count,
            outcome.Alerts.Count,
            first?.Severity.ToString() ?? string.Empty,
            first?.Assessment.Score.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            filesAtFirst,
            outcome.Highest?.ToString() ?? string.Empty,
            outcome.HighestScore,
            indicators);

        lock (Gate)
        {
            if (!File.Exists(FilePath))
            {
                File.WriteAllText(FilePath, Header + Environment.NewLine);
            }

            File.AppendAllText(FilePath, line + Environment.NewLine);
        }
    }
}
