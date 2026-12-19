using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.Alerts;

/// <summary>
/// The shape of one line of the alert log: what is written to disk, kept apart from the Alert model so that the file format does not change
/// when the model does. The time is in UTC, the severity and the indicator types are written as words, the score and the points of each
/// indicator are whole numbers, and affectedFiles holds every file (the console shows only the first few).
/// </summary>
public sealed class AlertLogEntryDto
{
    public DateTime TimeUtc { get; set; }

    public Severity Severity { get; set; }

    public int Score { get; set; }

    public List<IndicatorDto> Indicators { get; set; } = [];

    public List<string> AffectedFiles { get; set; } = [];

    public static AlertLogEntryDto FromModel(Alert alert) => new()
    {
        TimeUtc = alert.Time.UtcDateTime,
        Severity = alert.Severity,
        Score = alert.Assessment.Score,
        Indicators = [.. alert.Assessment.Indicators.Select(i => new IndicatorDto
        {
            Type = i.Type,
            DistinctFiles = i.DistinctFiles,
            Points = i.Points,
            MaxPoints = i.MaxPoints,
            Description = i.Description,
        })],
        AffectedFiles = [.. alert.Assessment.AffectedFiles],
    };

    public sealed class IndicatorDto
    {
        public IndicatorType Type { get; set; }

        public int DistinctFiles { get; set; }

        public int Points { get; set; }

        public int MaxPoints { get; set; }

        public string Description { get; set; } = "";
    }
}
