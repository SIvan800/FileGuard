namespace FileGuard.Core.Models;

/// <summary>
/// What the user is told: the moment (taken from the signals, not from a clock), the severity, and the assessment that justifies it,
/// with the evidence behind it and every affected file. It is the unit that alert sinks receive.
/// </summary>
public sealed record Alert(DateTimeOffset Time, Severity Severity, RiskAssessment Assessment);
