using FileGuard.Cli.Hosting;
using FileGuard.Cli.Ui;
using FileGuard.Core.Detection;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.Alerts;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FileGuard.Cli.Composition;

/// <summary>
/// The one place where FileGuard's components are connected to each other (the "composition root").
/// Components never create their own helpers; each one only declares what it needs, for example "something that can list files",
/// and this file decides which real class provides it. That is dependency injection (DI): the .NET host reads these
/// registrations and builds every object with the right helpers already in place.
/// The payoff is that Core stays free of disk code, tests can plug in fakes instead of the real classes,
/// and replacing a component later means changing a single line here.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all of FileGuard's components, using the given settings.
    /// Program.cs calls it when the program starts, and the integration tests call it to build the same program.
    /// </summary>
    public static IServiceCollection AddFileGuard(this IServiceCollection services, FileGuardSettings settings)
    {
        // Configuration and clock
        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);

        // Infrastructure: the real disk access behind the contracts defined in Core
        services.AddSingleton<IFileEnumerator, FileEnumerator>();
        services.AddSingleton<IFileContentReader, FileContentReader>();
        services.AddSingleton<IBaselineStore>(_ => new JsonBaselineStore(settings.BaselineDirectory));
        services.AddSingleton<IDirectoryPermissionsValidator, DirectoryPermissionsValidator>();

        // Logic and startup sequence
        services.AddSingleton(settings.Canary);
        services.AddSingleton<ICanaryFileWriter, CanaryFileWriter>();
        services.AddSingleton<ICanaryService, CanaryService>();
        services.AddSingleton<ICreateBaselineService, CreateBaselineService>();
        services.AddSingleton<StartupRunner>();

        // Live monitoring: the queues, the workers that read them, and the host service that runs them.
        // Each of these must be a single shared instance, because they pass work to each other through the queues they hold.
        services.AddLogging();
        services.AddSingleton<ReconciliationTrigger>();
        services.AddSingleton<RawEventQueue>();
        services.AddSingleton<AnalysisQueue>();
        services.AddSingleton<RetryPolicy>();
        services.AddSingleton<ChangeTracker>();
        services.AddSingleton<FileActivityMonitor>();

        // The detectors of file characteristics. The analyzer runs all of them on every verified change;
        // adding a detector is one more line here.
        services.AddSingleton(settings.Detection);
        services.AddSingleton<IFileChangeDetector, EntropyIncreaseDetector>();
        services.AddSingleton<IFileChangeDetector, SuffixDetector>();
        services.AddSingleton<IFileChangeDetector, RansomNoteDetector>();
        services.AddSingleton<IFileChangeDetector, CanaryDetector>();

        // The risk score: signals from the activity monitor and the detectors meet in the SignalQueue, and the evaluator weighs them
        // and hands every alert to all the alert outputs (the console and the alert log).
        services.AddSingleton(settings.Risk);
        services.AddSingleton<SignalQueue>();
        services.AddSingleton<SuffixRenameGrace>();
        services.AddSingleton<RiskScorer>();
        services.AddSingleton<IAlertSink>(_ => new ConsoleAlertSink(Console.Out, settings.Risk.ConsoleFilesShown));
        services.AddSingleton<IAlertSink>(_ => new JsonLinesAlertLog(settings.BaselineDirectory));
        services.AddSingleton<IScoreObserver>(_ => new ConsoleScoreLine(Console.Out));
        services.AddSingleton<RiskEvaluator>();

        services.AddSingleton<EventDispatcher>();
        services.AddSingleton<FileChangeAnalyzer>();
        services.AddSingleton<ReconciliationService>();
        services.AddSingleton<WatcherSource>();
        services.AddHostedService<FileGuardHostedService>();

        return services;
    }
}
