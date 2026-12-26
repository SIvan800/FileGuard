namespace FileGuard.Core.Settings;

/// <summary>
/// The gatekeeper for the user's configuration. It is the first thing StartupRunner runs, before FileGuard touches any directory.
/// It answers one question: "do the settings in appsettings.json make sense?" - how many directories are monitored,
/// that each one is a full path, that the directories do not overlap, and that the baseline directory is kept outside them.
/// It only reads the text of the settings. Whether the directories really exist and can be written to
/// is checked afterwards by DirectoryPermissionsValidator.
/// It also checks that the monitoring timings (queue size, retries, scan intervals), the file activity windows, the detection settings, the canary names and the risk settings are sensible.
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
        ValidateDetection(settings.Detection, errors);
        ValidateCanary(settings.Canary, errors);
        ValidateRisk(settings.Risk, errors);
        return errors;
    }

    /// <summary>
    /// The evidence window must be longer than zero, every file count must be at least 1, every weight must be between 0 and 100 and the five
    /// weights must add up to exactly 100 (so the score is a percentage), and the three severity thresholds must be between 1 and 100 and strictly rise from Info to Critical.
    /// </summary>
    private static void ValidateRisk(RiskSettings risk, List<string> errors)
    {
        RequirePositive(risk.Window, "Risk:Window", errors);
        RequireAtLeastOne(risk.EntropyIncreaseFilesForFullWeight, "Risk:EntropyIncreaseFilesForFullWeight", errors);
        RequireAtLeastOne(risk.SuspiciousSuffixFilesForFullWeight, "Risk:SuspiciousSuffixFilesForFullWeight", errors);
        RequireAtLeastOne(risk.ConsoleFilesShown, "Risk:ConsoleFilesShown", errors);

        var weights = risk.Weights;
        RequireWithin(weights.ChangeRate, 0, "Risk:Weights:ChangeRate", errors);
        RequireWithin(weights.EntropyIncrease, 0, "Risk:Weights:EntropyIncrease", errors);
        RequireWithin(weights.SuspiciousSuffix, 0, "Risk:Weights:SuspiciousSuffix", errors);
        RequireWithin(weights.RansomNote, 0, "Risk:Weights:RansomNote", errors);
        RequireWithin(weights.Canary, 0, "Risk:Weights:Canary", errors);

        var total = weights.ChangeRate + weights.EntropyIncrease + weights.SuspiciousSuffix + weights.RansomNote + weights.Canary;
        if (total != 100)
        {
            errors.Add($"The five Risk:Weights must add up to 100 (they add up to {total}). Use 0 for a type of evidence that should not count.");
        }

        var thresholds = risk.Thresholds;
        RequireWithin(thresholds.Info, 1, "Risk:Thresholds:Info", errors);
        RequireWithin(thresholds.Warning, 1, "Risk:Thresholds:Warning", errors);
        RequireWithin(thresholds.Critical, 1, "Risk:Thresholds:Critical", errors);

        if (thresholds.Warning <= thresholds.Info)
        {
            errors.Add("Risk:Thresholds:Warning must be higher than Risk:Thresholds:Info.");
        }

        if (thresholds.Critical <= thresholds.Warning)
        {
            errors.Add("Risk:Thresholds:Critical must be higher than Risk:Thresholds:Warning.");
        }
    }

    private static void RequireWithin(int value, int minimum, string name, List<string> errors)
    {
        if (value < minimum || value > 100)
        {
            errors.Add($"{name} must be between {minimum} and 100.");
        }
    }

    private static void RequireAtLeastOne(int value, string name, List<string> errors)
    {
        if (value < 1)
        {
            errors.Add($"{name} must be at least 1.");
        }
    }

    /// <summary>
    /// There must be at least one canary name. Each must be a plain file name (not a path, not blank, no characters Windows does not allow),
    /// and no two may be the same name, because file names are not case-sensitive on Windows.
    /// </summary>
    private static void ValidateCanary(CanarySettings canary, List<string> errors)
    {
        var names = canary.EffectiveFileNames;

        if (names.Count == 0)
        {
            errors.Add("Canary:FileNames must contain at least one file name.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i];

            if (string.IsNullOrWhiteSpace(name)
                || name is "." or ".."
                || name != name.Trim()
                || name.EndsWith('.')
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                errors.Add($"Canary:FileNames[{i}] ('{name}') must be a plain file name, for example \"Important-Notes.txt\": no directory, no spaces at the ends, no trailing dot and none of the characters \\ / : * ? \" < > |.");
            }
            else if (!seen.Add(name))
            {
                errors.Add($"Canary:FileNames[{i}] ('{name}') is listed more than once (file names are not case-sensitive).");
            }
        }
    }

    /// <summary>
    /// The entropy numbers must be inside their scales, each suspicious suffix must look like a suffix (a dot and at least one character,
    /// no spaces or path separators), and each ransom-note pattern must not be blank.
    /// </summary>
    private static void ValidateDetection(DetectionSettings detection, List<string> errors)
    {
        var entropy = detection.EntropyIncrease;

        if (double.IsNaN(entropy.MinimumIncrease) || entropy.MinimumIncrease <= 0 || entropy.MinimumIncrease > 8)
        {
            errors.Add("Detection:EntropyIncrease:MinimumIncrease must be more than 0 and at most 8 (entropy is measured in bits per byte, from 0 to 8).");
        }

        if (entropy.MinimumFileSizeBytes < 1)
        {
            errors.Add("Detection:EntropyIncrease:MinimumFileSizeBytes must be at least 1.");
        }

        if (detection.RenameGracePeriod < TimeSpan.Zero || detection.RenameGracePeriod > TimeSpan.FromMinutes(5))
        {
            errors.Add("Detection:RenameGracePeriod must be between 00:00:00 (off) and 00:05:00.");
        }

        for (var i = 0; i < detection.SuspiciousSuffixes.Count; i++)
        {
            var suffix = detection.SuspiciousSuffixes[i];

            if (string.IsNullOrWhiteSpace(suffix)
                || suffix.Length < 2
                || suffix[0] != '.'
                || suffix.Any(c => char.IsWhiteSpace(c) || c is '\\' or '/' or '*' or '?'))
            {
                errors.Add($"Detection:SuspiciousSuffixes[{i}] ('{suffix}') must start with a dot, have at least one character after it, and contain no spaces, path separators or wildcards (for example \".abc\").");
            }
        }

        for (var i = 0; i < detection.RansomNotePatterns.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(detection.RansomNotePatterns[i]))
            {
                errors.Add($"Detection:RansomNotePatterns[{i}] is empty.");
            }
        }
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
