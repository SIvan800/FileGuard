using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract of an alert output: somewhere an alert can be delivered, such as the console or a log file.
/// RiskEvaluator hands every alert to all registered sinks and knows nothing else about them, so Core never depends on the console or on
/// the disk. Adding an output means one class that implements this and one registration.
/// </summary>
public interface IAlertSink
{
    /// <summary>
    /// Delivers one alert. A sink that cannot deliver may throw; the evaluator logs that and still delivers the alert to the other sinks.
    /// </summary>
    Task PublishAsync(Alert alert, CancellationToken cancellationToken = default);
}
