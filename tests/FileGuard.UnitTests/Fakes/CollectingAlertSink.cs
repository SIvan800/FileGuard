using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// An alert output that keeps every alert it receives, so a test can check what the user would have been told. It can also be made to fail,
/// to test that one broken output does not stop the others.
/// </summary>
public sealed class CollectingAlertSink : IAlertSink
{
    private readonly object _gate = new();
    private readonly List<Alert> _alerts = [];

    public bool Fails { get; init; }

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
        if (Fails)
        {
            throw new IOException("The disk is full.");
        }

        lock (_gate)
        {
            _alerts.Add(alert);
        }

        return Task.CompletedTask;
    }
}
