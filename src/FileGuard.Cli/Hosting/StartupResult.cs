using FileGuard.Core.Models;

namespace FileGuard.Cli.Hosting;

/// <summary>
/// What StartupRunner hands back to Program.cs: the program's exit code, and, when startup succeeded,
/// the baseline that monitoring will compare against.
/// </summary>
public sealed record StartupResult(int ExitCode, Baseline? Baseline = null);
