using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// The entry point of FileGuard. It does three things: read the user's settings, connect the components
// (see ServiceCollectionExtensions), and hand control to StartupRunner. The returned number is the program's exit code.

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

builder.Services.AddFileGuard(settings);
using var host = builder.Build();

// Ctrl+C asks the running work to stop cleanly instead of killing the process in the middle of a save.
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

var rebaseline = args.Contains("--rebaseline", StringComparer.OrdinalIgnoreCase);

try
{
    return await host.Services.GetRequiredService<StartupRunner>().RunAsync(rebaseline, Console.Out, cancellation.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Cancelled.");
    return StartupRunner.Failure;
}
