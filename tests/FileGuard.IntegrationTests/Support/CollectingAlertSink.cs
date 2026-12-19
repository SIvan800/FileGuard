using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.IntegrationTests.Support;

/// <summary>
/// An alert output that keeps every alert it receives, added next to the real outputs so a test can see exactly what the user would have been told.
/// </summary>
public sealed class CollectingAlertSink : IAlertSink
{
    private readonly object _gate = new();
    private readonly List<Alert> _alerts = [];

    public IReadOnlyList<Alert> Alerts
    {
        get
        {
            lock (_gate)
            {
                return [.. _alerts];
            }
        }
    }

    public Task PublishAsync(Alert alert, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _alerts.Add(alert);
        }

        return Task.CompletedTask;
    }
}
