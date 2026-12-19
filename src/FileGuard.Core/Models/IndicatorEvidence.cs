namespace FileGuard.Core.Models;

/// <summary>
/// What the signals of one indicator type add up to inside the time window: how many different files they concern (for the change rate,
/// the number of files of the window that crossed its limit), how many points that earns out of the most the type can earn
/// (MaxPoints is its weight), and a sentence that says what was seen in words for the alert.
/// </summary>
public sealed record IndicatorEvidence(IndicatorType Type, int DistinctFiles, int Points, int MaxPoints, string Description);
