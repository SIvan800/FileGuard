using System.Globalization;

namespace FileGuard.Simulator;

/// <summary>
/// The command line of the simulator: init, list, run and reset. It reads the arguments, calls the sandbox and prints what happened;
/// the work itself is in <see cref="Sandbox"/> and the scenarios, so the tests can use those directly. It returns the program's exit code:
/// 0 for success, 1 when the simulator refused or failed, 2 when the command line was wrong.
/// </summary>
public static class SimulatorCli
{
    private const string Usage = """
        FileGuard.Simulator - acts out ransomware-like behaviour, and ordinary user activity, on generated test files, to test FileGuard.
        It works only in a sandbox directory that it created itself, and only on the files it generated there.

        Commands:
          init  --directory <dir> [--files <n>] [--seed <n>]   create the sandbox (a new or empty directory) and generate the test files
          list                                                  show the scenarios
          run   <scenario|all> --directory <dir> [options]      act out a scenario ("all" runs every scenario, with a reset before each)
          reset --directory <dir>                               delete the generated files and generate the same ones again
          remove --directory <dir>                              delete the whole sandbox (only what the simulator created)

        Options of run:
          --files <n>          how many files to work on (counted after --types)
          --types <list>       which types of file to work on: text, office (.docx), pdf, image (.jpg), all; comma-separated (default all)
          --delay <seconds>    the pause after each file
          --portion <0-1>      partial-encryption: the share of each file that is overwritten
          --mode <head|intermittent>   partial-encryption: which bytes are overwritten
          --suffix <.ext>      add this suffix to each file name (the encryption scenarios and rename-only)
          --drop-note          leave a ransom-note-like file (HOW_TO_DECRYPT.txt, plainly marked as a simulation) in each attacked directory
          --hit-canaries       also attack FileGuard's canary files (Important-Notes.txt and Meeting-Notes.txt) in the test files directory
          --reset-after        reset the sandbox when the scenario has finished (nothing is reset automatically otherwise)

        FileGuard should monitor <directory>\testfiles. Take FileGuard's baseline after "init" and before "run", and stop FileGuard before "reset".
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken cancellationToken = default)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
            {
                output.WriteLine(Usage);
                return args.Length == 0 ? 2 : 0;
            }

            var command = args[0].ToLowerInvariant();
            return command switch
            {
                "list" => List(output),
                "init" => Init(Parse(args[1..], []), output),
                "reset" => Reset(Parse(args[1..], []), output),
                "remove" => Remove(Parse(args[1..], []), output),
                "run" => await RunScenarioAsync(args[1..], output, cancellationToken),
                _ => Reject(output, $"Unknown command '{args[0]}'."),
            };
        }
        catch (UsageException ex)
        {
            return Reject(output, ex.Message);
        }
        catch (Exception ex) when (ex is SandboxException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"Refused: {ex.Message}");
            return 1;
        }
        catch (OperationCanceledException)
        {
            output.WriteLine("Stopped.");
            return 1;
        }
    }

    private static int List(TextWriter output)
    {
        foreach (var scenario in ScenarioCatalog.All)
        {
            output.WriteLine($"  {scenario.Name,-24} {(scenario.IsLegitimate ? "[legitimate] " : string.Empty)}{scenario.Description}");
        }

        return 0;
    }

    private static int Init(Dictionary<string, string?> options, TextWriter output)
    {
        var sandbox = Sandbox.Initialize(
            Required(options, "directory"),
            IntOption(options, "files") ?? Sandbox.DefaultFileCount,
            IntOption(options, "seed") ?? Sandbox.DefaultSeed);

        output.WriteLine($"Sandbox created: {sandbox.Location.Root}");
        output.WriteLine($"{sandbox.Files.FileCount} test files generated. Monitor this directory with FileGuard: {sandbox.TestFilesDirectory}");
        return 0;
    }

    private static int Reset(Dictionary<string, string?> options, TextWriter output)
    {
        var sandbox = Sandbox.Open(Required(options, "directory"));
        var untouched = sandbox.Reset();

        output.WriteLine($"Reset: {sandbox.Files.FileCount} test files generated again, action log cleared.");
        if (untouched > 0)
        {
            output.WriteLine($"{untouched} other files in the test files directory (not created by the simulator, for example FileGuard's canary files) were left alone.");
        }

        return 0;
    }

    private static int Remove(Dictionary<string, string?> options, TextWriter output)
    {
        var sandbox = Sandbox.Open(Required(options, "directory"));
        var leftover = sandbox.Remove();

        if (leftover == 0)
        {
            output.WriteLine("The sandbox was removed.");
        }
        else
        {
            output.WriteLine($"The files that the simulator created were deleted, but {leftover} other files in the test files directory (not created by the simulator, for example FileGuard's canary files) were left alone, so the sandbox directory stays. Delete them yourself, then run remove again.");
        }

        return 0;
    }

    private static async Task<int> RunScenarioAsync(string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            throw new UsageException("run needs a scenario name, or 'all'. See 'list'.");
        }

        var name = args[0];
        var parsed = Parse(args[1..], ["drop-note", "hit-canaries", "reset-after"]);
        var options = new ScenarioOptions
        {
            Files = IntOption(parsed, "files"),
            Types = TypesOption(parsed),
            Delay = parsed.ContainsKey("delay") ? TimeSpan.FromSeconds(DoubleOption(parsed, "delay")!.Value) : null,
            Portion = DoubleOption(parsed, "portion"),
            Mode = ModeOption(parsed),
            Suffix = SuffixOption(parsed),
            DropNote = parsed.ContainsKey("drop-note"),
            HitCanaries = parsed.ContainsKey("hit-canaries"),
        };

        var scenarios = string.Equals(name, "all", StringComparison.OrdinalIgnoreCase)
            ? ScenarioCatalog.All
            : [ScenarioCatalog.Find(name) ?? throw new UsageException($"Unknown scenario '{name}'. See 'list'.")];

        var sandbox = Sandbox.Open(Required(parsed, "directory"));

        for (var index = 0; index < scenarios.Count; index++)
        {
            if (index > 0)
            {
                sandbox.Reset();
            }

            var scenario = scenarios[index];
            output.WriteLine($"Running {scenario.Name}{(scenario.IsLegitimate ? " (legitimate activity)" : string.Empty)} ...");
            await sandbox.RunAsync(scenario, options, cancellationToken);
            output.WriteLine($"Done: {sandbox.Log.Read().Count} actions, recorded in {sandbox.Log.Path}");
        }

        if (parsed.ContainsKey("reset-after"))
        {
            sandbox.Reset();
            output.WriteLine("Reset: the test files are back as they were generated, and the action log was cleared.");
        }

        return 0;
    }

    private static int Reject(TextWriter output, string message)
    {
        output.WriteLine(message);
        output.WriteLine();
        output.WriteLine(Usage);
        return 2;
    }

    // "--name value" pairs, and flags that have no value. The names are lower case without the dashes.
    private static Dictionary<string, string?> Parse(string[] args, string[] flags)
    {
        var known = new HashSet<string>(["directory", "files", "seed", "delay", "portion", "mode", "suffix", "types", .. flags]);
        var result = new Dictionary<string, string?>();

        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"Unexpected '{args[i]}'.");
            }

            var key = args[i][2..].ToLowerInvariant();
            if (!known.Contains(key))
            {
                throw new UsageException($"Unknown option '{args[i]}'.");
            }

            if (flags.Contains(key))
            {
                result[key] = null;
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                result[key] = args[++i];
            }
            else
            {
                throw new UsageException($"Option '{args[i]}' needs a value.");
            }
        }

        return result;
    }

    private static string Required(Dictionary<string, string?> options, string key) =>
        options.GetValueOrDefault(key) ?? throw new UsageException($"--{key} is required.");

    private static int? IntOption(Dictionary<string, string?> options, string key) =>
        options.GetValueOrDefault(key) is { } text
            ? int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0
                ? value
                : throw new UsageException($"--{key} must be a whole number, not '{text}'.")
            : null;

    private static double? DoubleOption(Dictionary<string, string?> options, string key) =>
        options.GetValueOrDefault(key) is { } text
            ? double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= 0
                ? value
                : throw new UsageException($"--{key} must be a number, not '{text}'.")
            : null;

    private static PartialMode? ModeOption(Dictionary<string, string?> options) =>
        options.GetValueOrDefault("mode") is { } text
            ? Enum.TryParse<PartialMode>(text, ignoreCase: true, out var mode)
                ? mode
                : throw new UsageException($"--mode must be head or intermittent, not '{text}'.")
            : null;

    private static TestFileType TypesOption(Dictionary<string, string?> options)
    {
        try
        {
            return options.GetValueOrDefault("types") is { } text ? TestFileTypes.Parse(text) : TestFileType.All;
        }
        catch (FormatException ex)
        {
            throw new UsageException(ex.Message);
        }
    }

    private static string? SuffixOption(Dictionary<string, string?> options) =>
        options.GetValueOrDefault("suffix") is { } text
            ? text.Length > 1 && text[0] == '.' && text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                ? text
                : throw new UsageException($"--suffix must start with a dot, for example .locked, not '{text}'.")
            : null;

    private sealed class UsageException(string message) : Exception(message);
}
