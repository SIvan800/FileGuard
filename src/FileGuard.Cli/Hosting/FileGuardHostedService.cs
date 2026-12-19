using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.FileSystem;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FileGuard.Cli.Hosting;

/// <summary>
/// The part of FileGuard that keeps running after startup is done. The .NET host starts it when Program.cs calls RunAsync,
/// and stops it when the user presses Ctrl+C. It starts the four background loops (the dispatcher, the analyzer, the risk evaluator and the
/// reconciliation scans),
/// then the file system watchers, then asks for the first scan.
/// The order matters: the loops are ready before the first event can arrive, and the watchers start before the startup scan,
/// so a change made in between is seen by at least one of them and cannot fall into a gap.
/// If any loop fails, the service fails too, which stops FileGuard with an error instead of leaving it running without protection.
/// </summary>
public sealed class FileGuardHostedService(
    FileGuardSettings settings,
    EventDispatcher dispatcher,
    FileChangeAnalyzer analyzer,
    RiskEvaluator riskEvaluator,
    ReconciliationService reconciliation,
    WatcherSource watchers,
    ReconciliationTrigger trigger,
    ILogger<FileGuardHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = new[]
        {
            Task.Run(() => dispatcher.RunAsync(stoppingToken), CancellationToken.None),
            Task.Run(() => analyzer.RunAsync(stoppingToken), CancellationToken.None),
            Task.Run(() => riskEvaluator.RunAsync(stoppingToken), CancellationToken.None),
            Task.Run(() => reconciliation.RunAsync(stoppingToken), CancellationToken.None),
        };

        try
        {
            watchers.Start(settings.MonitoredDirectories);
            trigger.Request(ScanReasons.Startup);
            logger.LogInformation("Monitoring {Count} director{Suffix}. Press Ctrl+C to stop.",
                settings.MonitoredDirectories.Count, settings.MonitoredDirectories.Count == 1 ? "y" : "ies");

            var finished = await Task.WhenAny(loops);
            await finished;
        }
        finally
        {
            watchers.Dispose();
        }
    }
}
