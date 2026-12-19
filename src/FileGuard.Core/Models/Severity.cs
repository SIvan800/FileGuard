namespace FileGuard.Core.Models;

/// <summary>
/// How serious an alert is, in three levels. The order matters: a higher value is more serious, so two severities can be compared
/// to see whether an incident has become worse.
/// Info is a notice that something is worth a look, Warning is suspicious activity, and Critical is activity that strongly resembles
/// an attack in progress. None of them says that ransomware was found: the levels grade the evidence, they do not name a cause.
/// The scores at which each level starts are settings (RiskThresholds); RiskScorer applies them.
/// </summary>
public enum Severity
{
    Info = 1,
    Warning = 2,
    Critical = 3,
}
