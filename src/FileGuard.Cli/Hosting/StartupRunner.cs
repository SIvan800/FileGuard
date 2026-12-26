using FileGuard.Cli.Ui;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Cli.Hosting;

/// <summary>
/// The conductor of FileGuard's startup. It runs the startup steps in a fixed order and decides what happens at each one,
/// but does no real work itself: it asks SettingsValidator whether the settings make sense, IDirectoryPermissionsValidator
/// whether the directories can be used, IBaselineStore whether a baseline was already saved, ICanaryService to place the decoy files,
/// ICreateBaselineService to take a new snapshot, and BaselineSummary, BaselineAdvice and RiskScoreSummary to show the result.
/// It also runs the one maintenance command that needs the same checks, --restore-canaries (RestoreCanariesAsync).
/// It only knows these components through their interfaces; which real classes are used is decided in AddFileGuard.
/// Program.cs starts it once, when FileGuard launches. Each step runs only if the previous one succeeded;
/// a failing step prints all of its problems and stops FileGuard with exit code 1.
/// When it succeeds, Program.cs starts the live monitoring (FileGuardHostedService) with the baseline it returns.
/// </summary>
public sealed class StartupRunner(
    FileGuardSettings settings,
    IDirectoryPermissionsValidator directoryPermissionsValidator,
    IBaselineStore baselineStore,
    ICanaryService canaryService,
    ICreateBaselineService createBaseline)
{
    /// <summary>
    /// Exit code for "FileGuard started correctly".
    /// </summary>
    public const int Success = 0;

    /// <summary>
    /// Exit code for "FileGuard stopped because of a problem the user must fix".
    /// </summary>
    public const int Failure = 1;

    /// <summary>
    /// Runs the whole startup sequence and returns the exit code of the program, together with the baseline that
    /// monitoring will compare against when startup succeeded.
    /// The sequence is: check the settings, check the directories, then either keep the baseline that already exists
    /// or build a new one.
    /// The rebaseline option is the user's explicit request (the --rebaseline command-line option) to ignore any saved baseline
    /// and replace it with a new snapshot. Without it a saved baseline is always kept, because the baseline should only change
    /// when the user decides so: if FileGuard rebuilt it on every start, changes made by an attacker would silently become "trusted".
    /// </summary>
    /// <param name="rebaseline">True when the user started FileGuard with --rebaseline.</param>
    /// <param name="output">Where all messages are written (the console in production, a StringWriter in tests).</param>
    /// <param name="cancellationToken">Cancelled when the user presses Ctrl+C, so a long scan can stop cleanly.</param>
    /// <returns>An exit code of Success (0) with the baseline when startup completed, or Failure (1) when a problem stopped it.</returns>
    public async Task<StartupResult> RunAsync(bool rebaseline, TextWriter output, CancellationToken cancellationToken = default)
    {
        WriteWelcome(output);

        // Step 1: are the settings in appsettings.json sensible? (text rules only, nothing is touched on disk)
        output.WriteLine("Setting up: checking the settings...");
        var settingProblems = SettingsValidator.Validate(settings);
        if (settingProblems.Count > 0)
        {
            return Stop(output, "The settings in appsettings.json are not valid:", settingProblems);
        }

        // Step 2: can FileGuard really use the directories? (lists, creates and deletes test files and directories)
        output.WriteLine("Setting up: checking that the directories can be used...");
        var directoryProblems = directoryPermissionsValidator.Validate(settings);
        if (directoryProblems.Count > 0)
        {
            return Stop(output, "FileGuard cannot use these directories:", directoryProblems);
        }

        // Step 3: unless a new baseline was requested, look for the one saved earlier and keep it.
        if (!rebaseline)
        {
            output.WriteLine("Setting up: looking for a saved baseline...");
            var existing = await TryLoadAsync(output, cancellationToken);
            if (existing.Failed)
            {
                return new StartupResult(Failure);
            }

            if (existing.Baseline is not null)
            {
                return UseExisting(existing.Baseline, output);
            }
        }

        // Step 4: no baseline yet (or a new one was requested): place the canary files, take the snapshot (which includes them,
        // flagged), keep it, and show what it contains. Canaries are only ever placed here, and by --restore-canaries on request.
        output.WriteLine("Placing the canary files...");
        var planting = await canaryService.PlantAsync(settings.MonitoredDirectories, cancellationToken);
        if (planting.Problems.Count > 0)
        {
            return Stop(output, "FileGuard cannot place its canary files:", planting.Problems);
        }

        output.WriteLine($"Canary files: {planting.Created} created, {planting.Kept} already in place.");
        CanaryNotice.Write(planting.CanaryPaths, output);

        output.WriteLine("Scanning the monitored directories and building the baseline...");
        var baseline = await createBaseline.CreateAsync(settings.MonitoredDirectories, planting.CanaryPaths, cancellationToken);
        await baselineStore.SaveAsync(baseline, cancellationToken);

        output.WriteLine("Baseline created and saved.");
        BaselineSummary.Write(baseline, baselineStore.Location, output);
        BaselineAdvice.Write(baselineStore.Location, output);
        RiskScoreSummary.Write(settings.Risk, output);
        WriteReady(output);
        return new StartupResult(Success, baseline);
    }

    /// <summary>
    /// The greeting shown first at every normal start, so the user sees at once that FileGuard is starting and that the lines after it are setup steps.
    /// </summary>
    private static void WriteWelcome(TextWriter output)
    {
        const string border = "============================================================";

        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink(border));
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink(@"   _____ _ _       ____                     _"));
        output.WriteLine(ConsoleColors.Pink(@"  |  ___(_) | ___ / ___|_   _  __ _ _ __ __| |"));
        output.WriteLine(ConsoleColors.Pink(@"  | |_  | | |/ _ \ |  _| | | |/ _` | '__/ _` |"));
        output.WriteLine(ConsoleColors.Pink(@"  |  _| | | |  __/ |_| | |_| | (_| | | | (_| |"));
        output.WriteLine(ConsoleColors.Pink(@"  |_|   |_|_|\___|\____|\__,_|\__,_|_|  \__,_|"));
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink("   WELCOME TO FILEGUARD"));
        output.WriteLine(ConsoleColors.Pink("   Watching your files for signs of ransomware"));
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink(border));
        output.WriteLine();
        output.WriteLine(">>> Warming up the engines...");
        output.WriteLine();
    }

    /// <summary>
    /// The last line of a successful startup, shown after the summaries and before the live monitoring begins.
    /// </summary>
    private void WriteReady(TextWriter output)
    {
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink("All set. Starting to watch your files..."));
        output.WriteLine(ConsoleColors.Pink("Press S at any time to see the current risk score."));
        AlertLogNotice.Write(output);
        output.WriteLine();
    }

    /// <summary>
    /// The --restore-canaries command: writes the canary files of the saved baseline again where they are missing or have been changed,
    /// then stops (it does not start the monitoring). It runs the same checks as a normal start and needs a baseline for the configured
    /// directories, because the baseline is what says which files are canaries. The baseline itself is not changed: a restored canary has
    /// exactly the content the baseline recorded, so a FileGuard that is running at the same time, or the next start, finds nothing to report.
    /// </summary>
    /// <param name="output">Where all messages are written.</param>
    /// <param name="cancellationToken">Cancelled when the user presses Ctrl+C.</param>
    public async Task<StartupResult> RestoreCanariesAsync(TextWriter output, CancellationToken cancellationToken = default)
    {
        var settingProblems = SettingsValidator.Validate(settings);
        if (settingProblems.Count > 0)
        {
            return Stop(output, "The settings in appsettings.json are not valid:", settingProblems);
        }

        var directoryProblems = directoryPermissionsValidator.Validate(settings);
        if (directoryProblems.Count > 0)
        {
            return Stop(output, "FileGuard cannot use these directories:", directoryProblems);
        }

        var existing = await TryLoadAsync(output, cancellationToken);
        if (existing.Failed)
        {
            return new StartupResult(Failure);
        }

        if (existing.Baseline is null)
        {
            output.WriteLine("Error: there is no baseline yet, so there are no canary files to restore. Run FileGuard once without options to create the baseline and the canary files.");
            return new StartupResult(Failure);
        }

        if (HasDifferentDirectories(existing.Baseline, output))
        {
            return new StartupResult(Failure);
        }

        if (!existing.Baseline.Entries.Any(e => e.IsCanary))
        {
            output.WriteLine("This baseline has no canary files. Run FileGuard with --rebaseline to place them.");
            return new StartupResult(Failure);
        }

        var restoration = await canaryService.RestoreAsync(existing.Baseline, cancellationToken);

        foreach (var path in restoration.Restored)
        {
            output.WriteLine($"Restored canary file: {path}");
        }

        output.WriteLine($"Canary files restored: {restoration.Restored.Count}. Already intact: {restoration.Intact}.");

        if (restoration.Problems.Count > 0)
        {
            return Stop(output, "Some canary files could not be restored:", restoration.Problems);
        }

        return new StartupResult(Success);
    }

    /// <summary>
    /// Asks the store for the baseline saved by an earlier run.
    /// There are three possible outcomes: no baseline yet (a null baseline), a baseline that was loaded,
    /// or a baseline file that exists but is damaged. In the last case the problem is printed here,
    /// together with the way out (--rebaseline), and Failed is true so the caller stops.
    /// </summary>
    private async Task<(Baseline? Baseline, bool Failed)> TryLoadAsync(TextWriter output, CancellationToken cancellationToken)
    {
        try
        {
            return (await baselineStore.LoadAsync(cancellationToken), false);
        }
        catch (InvalidDataException ex)
        {
            output.WriteLine($"Error: {ex.Message}");
            output.WriteLine("Run FileGuard with --rebaseline to replace it with a new baseline.");
            return (null, true);
        }
    }

    /// <summary>
    /// Handles the case where a baseline already exists and the user did not ask for a new one.
    /// It first checks that the saved baseline belongs to the directories currently configured. If the directories were changed
    /// in appsettings.json, FileGuard refuses to continue: the old baseline describes other directories, and replacing it
    /// quietly would be a decision that belongs to the user. Otherwise the saved baseline is kept untouched and its summary is shown.
    /// </summary>
    private StartupResult UseExisting(Baseline existing, TextWriter output)
    {
        if (HasDifferentDirectories(existing, output))
        {
            return new StartupResult(Failure);
        }

        output.WriteLine(ConsoleColors.Pink("Existing baseline loaded. Run FileGuard with --rebaseline to build a new one."));
        BaselineSummary.Write(existing, baselineStore.Location, output);
        RiskScoreSummary.Write(settings.Risk, output);

        // Canaries are never placed at a normal start (that would hide tampering that happened while FileGuard was off),
        // so a baseline from before canaries existed stays without them until the user asks.
        if (!existing.Entries.Any(e => e.IsCanary))
        {
            output.WriteLine();
            output.WriteLine("Note: this baseline has no canary files. Run FileGuard with --rebaseline to place them.");
        }

        WriteReady(output);
        return new StartupResult(Success, existing);
    }

    /// <summary>
    /// True (after printing why) when the saved baseline belongs to other directories than the ones configured now.
    /// </summary>
    private bool HasDifferentDirectories(Baseline existing, TextWriter output)
    {
        if (DirectoryPaths.SameSet(existing.MonitoredDirectories, settings.MonitoredDirectories))
        {
            return false;
        }

        output.WriteLine("Error: the existing baseline was created for different monitored directories:");
        foreach (var directory in existing.MonitoredDirectories)
        {
            output.WriteLine($"  {directory}");
        }

        output.WriteLine($"Baseline file: {baselineStore.Location}");
        output.WriteLine("Run FileGuard with --rebaseline to create a new baseline for the directories in appsettings.json.");
        return true;
    }

    /// <summary>
    /// Reports a failed step: prints a heading and one line per problem, and returns the failure exit code.
    /// Every step that can fail ends through here, so all errors look the same to the user.
    /// </summary>
    private static StartupResult Stop(TextWriter output, string heading, IReadOnlyList<string> problems)
    {
        output.WriteLine(heading);
        foreach (var problem in problems)
        {
            output.WriteLine($"  - {problem}");
        }

        return new StartupResult(Failure);
    }
}
