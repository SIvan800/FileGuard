using System.Text;
using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// Runs one experiment: the real FileGuard, with the settings that ship in appsettings.json, monitors a sandbox while the simulator acts out
/// one scenario, and the alerts it raised are collected next to the simulator's own action log. Only the timings of the pipeline are made faster,
/// as in the other end-to-end tests, and the metadata scan is switched off so that the watcher alone reports each change (a scan that sees a
/// rename reports it as a deletion and a creation, which would blur the experiment). Everything else, including the weights, the thresholds, the
/// suffix and note lists and the rate windows, is exactly what a user gets.
/// </summary>
internal sealed class ExperimentHost(ITestOutputHelper output) : IAsyncDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CapturingLoggerProvider _log = new();
    private readonly CollectingAlertSink _alerts = new();
    private ServiceProvider? _services;
    private IHostedService? _monitor;

    public async Task<Outcome> RunAsync(string scenario, ScenarioOptions options, int files = 60, Action<FileGuardSettings>? configure = null)
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files);
        var settings = SettingsFor(sandbox.TestFilesDirectory);
        configure?.Invoke(settings);

        _services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(_log).SetMinimumLevel(LogLevel.Debug))
            .AddFileGuard(settings)
            .AddSingleton<IAlertSink>(_alerts)
            .BuildServiceProvider();

        var startup = await _services.GetRequiredService<StartupRunner>().RunAsync(false, new StringWriter());
        Assert.Equal(StartupRunner.Success, startup.ExitCode);
        _services.GetRequiredService<ChangeTracker>().Load(startup.Baseline!);
        _monitor = _services.GetServices<IHostedService>().Single();
        await _monitor.StartAsync(CancellationToken.None);

        var queue = _services.GetRequiredService<AnalysisQueue>();
        await Eventually.TrueAsync(() => _log.Contains("Scan finished") && queue.PendingCount == 0, "the startup scan to finish");
        await Task.Delay(300);

        await sandbox.RunAsync(ScenarioCatalog.Find(scenario)!, options);
        await WaitUntilQuietAsync(queue);

        var outcome = new Outcome(scenario, TestFileTypes.Format(options.Types), _alerts.Alerts, sandbox.Log.Read());
        EvaluationReport.Record(output, outcome);
        return outcome;
    }

    private FileGuardSettings SettingsFor(string testFilesDirectory)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(ShippedAppSettings())))
            .Build();

        var settings = configuration.GetSection("FileGuard").Get<FileGuardSettings>() ?? new FileGuardSettings();
        settings.MonitoredDirectories = [testFilesDirectory];
        settings.BaselineDirectory = _temp.Combine("baseline");
        settings.Pipeline = new PipelineSettings
        {
            MaxReadAttempts = 40,
            RetryDelay = TimeSpan.FromMilliseconds(50),
            MaxRetryDelay = TimeSpan.FromMilliseconds(100),
            WatcherRestartDelay = TimeSpan.FromMilliseconds(200),
        };
        settings.Reconciliation = new ReconciliationSettings
        {
            FullRehashOnStartup = true,
            MetadataScanInterval = TimeSpan.FromMinutes(30),
            FullRehashInterval = TimeSpan.FromHours(1),
            MinimumGapBetweenScans = TimeSpan.FromMilliseconds(100),
        };

        return settings;
    }

    private static string ShippedAppSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FileGuard.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, "src", "FileGuard.Cli", "appsettings.json"));
    }

    // FileGuard has gone quiet when its queue is empty and neither its log nor its alerts have changed for two seconds.
    private async Task WaitUntilQuietAsync(AnalysisQueue queue)
    {
        var last = (_alerts.Alerts.Count, _log.Messages.Count);
        var stableSince = DateTime.UtcNow;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
            var now = (_alerts.Alerts.Count, _log.Messages.Count);

            if (now != last || queue.PendingCount > 0)
            {
                last = now;
                stableSince = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - stableSince >= TimeSpan.FromSeconds(2))
            {
                return;
            }
        }

        throw new TimeoutException("FileGuard never went quiet.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_monitor is not null)
        {
            await _monitor.StopAsync(CancellationToken.None);
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        _temp.Dispose();
    }
}
