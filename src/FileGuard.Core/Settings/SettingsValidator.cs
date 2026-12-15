namespace FileGuard.Core.Settings;

/// <summary>
/// The gatekeeper for the user's configuration. It is the first thing StartupRunner runs, before FileGuard touches any directory.
/// It answers one question: "do the settings in appsettings.json make sense?" - how many directories are monitored,
/// that each one is a full path, that the directories do not overlap, and that the baseline directory is kept outside them.
/// It only reads the text of the settings. Whether the directories really exist and can be written to
/// is checked afterwards by DirectoryPermissionsValidator.
/// It also checks that the monitoring timings (queue size, retries, scan intervals) and the file activity windows are sensible numbers.
/// It reports every problem at once, so the user can fix the whole file in a single pass.
/// </summary>
public static class SettingsValidator
{
    public const int MaxMonitoredDirectories = 5;

    /// <summary>
    /// Checks the settings and returns one message per problem found.
    /// An empty list means the settings are valid.
    /// </summary>
    public static IReadOnlyList<string> Validate(FileGuardSettings settings)
    {
        var errors = new List<string>();
        var directories = settings.MonitoredDirectories;

        if (directories.Count == 0)
        {
            errors.Add("No monitored directories are configured. Add at least one full path to FileGuard:MonitoredDirectories in appsettings.json.");
        }
        else if (directories.Count > MaxMonitoredDirectories)
        {
            errors.Add($"At most {MaxMonitoredDirectories} monitored directories are allowed, but {directories.Count} are configured.");
        }

        // Only well-formed entries take part in the duplicate and nesting checks below.
        var wellFormed = new List<string>();
        for (var i = 0; i < directories.Count; i++)
        {
            var directory = directories[i];

            if (string.IsNullOrWhiteSpace(directory))
            {
                errors.Add($"MonitoredDirectories[{i}] is empty.");
            }
            else if (!DirectoryPaths.TryNormalize(directory, out _))
            {
                errors.Add($"'{directory}' is not a full path (for example C:\\FileGuardTest).");
            }
            else
            {
                wellFormed.Add(directory);
            }
        }

        for (var i = 0; i < wellFormed.Count; i++)
        {
            for (var j = i + 1; j < wellFormed.Count; j++)
            {
                var first = wellFormed[i];
                var second = wellFormed[j];

                if (DirectoryPaths.AreSame(first, second))
                {
                    errors.Add($"'{second}' is listed more than once (it is the same directory as '{first}').");
                }
                else if (DirectoryPaths.IsInside(second, first))
                {
                    errors.Add($"'{second}' is inside '{first}'. List only the outer directory.");
                }
                else if (DirectoryPaths.IsInside(first, second))
                {
                    errors.Add($"'{first}' is inside '{second}'. List only the outer directory.");
                }
            }
        }

        var baselineDirectory = settings.BaselineDirectory;
        if (string.IsNullOrWhiteSpace(baselineDirectory))
        {
            errors.Add("BaselineDirectory is empty.");
        }
        else if (!DirectoryPaths.TryNormalize(baselineDirectory, out _))
        {
            errors.Add($"BaselineDirectory '{baselineDirectory}' is not a full path (for example C:\\FileGuardBaseline).");
        }
        else
        {
            foreach (var directory in wellFormed)
            {
                if (DirectoryPaths.AreSame(baselineDirectory, directory) || DirectoryPaths.IsInside(baselineDirectory, directory))
                {
                    errors.Add($"BaselineDirectory '{baselineDirectory}' must not be the monitored directory '{directory}' or inside it, because FileGuard would monitor its own files.");
                }
            }
        }

        ValidateTimings(settings, errors);
        ValidateFileActivity(settings.FileActivity, errors);
        return errors;
    }

    /// <summary>
    /// There must be at least one time window, and each window needs a length and a limit that make sense.
    /// </summary>
    private static void ValidateFileActivity(FileActivitySettings activity, List<string> errors)
    {
        var rules = activity.EffectiveRules;

        if (rules.Count == 0)
        {
            errors.Add("FileActivity:Rules must contain at least one rule (a Window and a Threshold).");
        }

        for (var i = 0; i < rules.Count; i++)
        {
            RequirePositive(rules[i].Window, $"FileActivity:Rules[{i}]:Window", errors);

            if (rules[i].Threshold < 1)
            {
                errors.Add($"FileActivity:Rules[{i}]:Threshold must be at least 1.");
            }
        }
    }

    /// <summary>
    /// The pipeline and scan settings must be positive numbers and durations, and the full rehash must not be
    /// more frequent than the cheap scan (it would make the cheap scan pointless).
    /// </summary>
    private static void ValidateTimings(FileGuardSettings settings, List<string> errors)
    {
        var pipeline = settings.Pipeline;
        var reconciliation = settings.Reconciliation;

        if (pipeline.RawEventQueueCapacity < 1)
        {
            errors.Add("Pipeline:RawEventQueueCapacity must be at least 1.");
        }

        if (pipeline.MaxReadAttempts < 1)
        {
            errors.Add("Pipeline:MaxReadAttempts must be at least 1.");
        }

        RequirePositive(pipeline.RetryDelay, "Pipeline:RetryDelay", errors);
        RequirePositive(pipeline.MaxRetryDelay, "Pipeline:MaxRetryDelay", errors);
        RequirePositive(pipeline.WatcherRestartDelay, "Pipeline:WatcherRestartDelay", errors);
        RequirePositive(reconciliation.MetadataScanInterval, "Reconciliation:MetadataScanInterval", errors);
        RequirePositive(reconciliation.FullRehashInterval, "Reconciliation:FullRehashInterval", errors);
        RequirePositive(reconciliation.MinimumGapBetweenScans, "Reconciliation:MinimumGapBetweenScans", errors);

        if (pipeline.MaxRetryDelay < pipeline.RetryDelay)
        {
            errors.Add("Pipeline:MaxRetryDelay must not be shorter than Pipeline:RetryDelay.");
        }

        if (reconciliation.FullRehashInterval < reconciliation.MetadataScanInterval)
        {
            errors.Add("Reconciliation:FullRehashInterval must not be shorter than Reconciliation:MetadataScanInterval.");
        }
    }

    private static void RequirePositive(TimeSpan value, string name, List<string> errors)
    {
        if (value <= TimeSpan.Zero)
        {
            errors.Add($"{name} must be longer than zero.");
        }
    }
}
