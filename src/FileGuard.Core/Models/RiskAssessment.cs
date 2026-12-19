namespace FileGuard.Core.Models;

/// <summary>
/// The result of weighing all the evidence of the current time window together: one global assessment, never one per file.
/// Score is the sum of the points of all indicator types, from 0 to 100. Severity is null when the score is below the Info threshold.
/// Indicators lists every type that has any evidence at all, the one with the most points first, each with the points it earned.
/// AffectedFiles lists each affected file once (a file that was renamed appears once, under its latest name), sorted by path; it is built from
/// the signals that concern single files, so a rate-of-activity signal adds no files to it.
/// </summary>
public sealed record RiskAssessment(
    int Score,
    Severity? Severity,
    IReadOnlyList<IndicatorEvidence> Indicators,
    IReadOnlyList<string> AffectedFiles)
{
    /// <summary>
    /// The assessment of a window without any evidence.
    /// </summary>
    public static RiskAssessment Empty { get; } = new(0, null, [], []);
}
