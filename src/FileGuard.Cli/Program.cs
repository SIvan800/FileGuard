using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Cli.Ui;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

// The entry point of FileGuard. It reads the user's settings, connects the components (see ServiceCollectionExtensions),
// runs StartupRunner (checks and baseline), and then keeps FileGuard running as the live monitor until the user presses Ctrl+C.
// Two options change what a start does: --rebaseline replaces the saved baseline, and --restore-canaries repairs the canary files and exits.
// The returned number is the program's exit code.

// Load the configuration. appsettings.json is looked up next to the program, so it is found wherever FileGuard is started from.
HostApplicationBuilder builder;
try
{
    builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory,
    });
}
catch (InvalidDataException ex)
{
    Console.WriteLine($"appsettings.json could not be read: {ex.Message}");
    Console.WriteLine("Check that it is valid JSON. In JSON a backslash must be written twice, for example \"C:\\\\FileGuardTest\".");
    return StartupRunner.Failure;
}

// Turn the "FileGuard" section into a settings object, and fill in the default baseline directory if the user left it empty.
var settings = builder.Configuration.GetSection("FileGuard").Get<FileGuardSettings>() ?? new FileGuardSettings();

if (string.IsNullOrWhiteSpace(settings.BaselineDirectory))
{
    settings.BaselineDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FileGuard");
}

// One line per message on the console, with the time, so the stream of warnings is easy to read.
// Only warnings and errors are shown: the background work (watcher started, scans, the host's own start-up lines) is not
// something the user needs to see. The alerts themselves are written by the alert sink, not by the logger, so they always appear.
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddConsoleFormatter<ConsoleLogFormatter, ConsoleFormatterOptions>();
builder.Logging.AddConsole(options => options.FormatterName = ConsoleLogFormatter.FormatterName);

// Pink for FileGuard's own messages (banner, canary notice), when the console can show colour.
ConsoleColors.EnableIfSupported();

builder.Services.AddFileGuard(settings);
builder.Services.AddHostedService<StatusKeyListener>(); // the S key: shows the current risk score
using var host = builder.Build();

// Ctrl+C asks the running work to stop cleanly instead of killing the process in the middle of a save.
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

var rebaseline = args.Contains("--rebaseline", StringComparer.OrdinalIgnoreCase);
var restoreCanaries = args.Contains("--restore-canaries", StringComparer.OrdinalIgnoreCase);

if (rebaseline && restoreCanaries)
{
    Console.WriteLine("Use either --rebaseline or --restore-canaries, not both. --rebaseline already places the canary files again.");
    return StartupRunner.Failure;
}

var monitoring = false;

try
{
    // --restore-canaries writes the damaged canary files again and exits; it does not start the monitoring.
    if (restoreCanaries)
    {
        var restored = await host.Services.GetRequiredService<StartupRunner>().RestoreCanariesAsync(Console.Out, cancellation.Token);
        return restored.ExitCode;
    }

    var startup = await host.Services.GetRequiredService<StartupRunner>().RunAsync(rebaseline, Console.Out, cancellation.Token);
    if (startup.ExitCode != StartupRunner.Success)
    {
        return startup.ExitCode;
    }

    // Startup worked: hand the baseline to the tracker and run the live monitor until Ctrl+C.
    host.Services.GetRequiredService<ChangeTracker>().Load(startup.Baseline!);
    monitoring = true;
    await host.RunAsync(cancellation.Token);
    WriteStoppedNote();
    return StartupRunner.Success;
}
catch (OperationCanceledException)
{
    if (monitoring)
    {
        WriteStoppedNote();
    }

    Console.WriteLine("Cancelled.");
    return StartupRunner.Failure;
}

// The last thing the user sees when FileGuard stops: that every alert is recorded for later investigation.
void WriteStoppedNote()
{
    Console.WriteLine();
    Console.WriteLine(ConsoleColors.Pink("FileGuard stopped."));
    AlertLogNotice.Write(Console.Out);
}
