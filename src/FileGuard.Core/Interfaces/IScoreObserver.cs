using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// Somewhere the user can be told that the risk score moved without a new alert: an alert is published only when the severity rises, so a score
/// that goes from 20 to 40 inside Info would otherwise change silently. RiskEvaluator calls every registered observer when the score changes
/// and no alert was published for that change (an alert already shows its score), and only while there is something worth saying: the score
/// is, or was a moment ago, at least the Info threshold. Like IAlertSink it keeps Core free of the console.
/// </summary>
public interface IScoreObserver
{
    /// <summary>
    /// The score went from previousScore to newScore. Severity is the severity of the new score, or null when it is below the Info threshold.
    /// </summary>
    void ScoreChanged(int previousScore, int newScore, Severity? severity);
}
