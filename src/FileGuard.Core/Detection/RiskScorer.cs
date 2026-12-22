using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Detection;

/// <summary>
/// The calculation of the risk score, and the only place that knows how evidence turns into a severity. It is a pure function: it is given the
/// signals of the current window and returns a RiskAssessment, and it remembers nothing, reads no clock and touches no file. Which signals are
/// still inside the window, and when an alert is worth sending, are the business of RiskEvaluator.
/// It is a weighted sum, in three steps:
/// 1. Distinct files. Signals are grouped by file, not counted one by one. A rename links the old and the new path, so an encrypted "a.docx"
///    that becomes "a.docx.locked" is one file however many signals it gave. Paths are compared without regard to case.
/// 2. Points per indicator type. Each of the five types (change rate, entropy increase, suspicious suffix, ransom-note name, canary) earns up to
///    its weight (RiskWeights). The change rate, a ransom-note name and a canary earn the whole weight as soon as they are present. Entropy and
///    suffix earn a share that grows with the number of different files, from nothing up to the whole weight at EntropyIncreaseFilesForFullWeight
///    and SuspiciousSuffixFilesForFullWeight files (1 by default, so a single file earns the whole weight); more files do not add more points. Points are whole numbers (rounded per type).
/// 3. Score and severity. The score is the sum of the points, at most 100. A score at or above the Critical threshold is Critical, then Warning,
///    then Info (RiskThresholds); below Info there is no alert. Weak evidence is not thrown away: several weak pieces add up.
/// The weights and thresholds are placeholders with no source in the literature. There is no special rule yet for a canary: it counts like any
/// other type, so a canary alone scores its weight and nothing more. The rules never say that ransomware was found: they grade how much
/// independent evidence agrees.
/// A detection signal of a type that is not one of the four known ones is ignored, so a new detector needs its own indicator type here.
/// </summary>
public sealed class RiskScorer(RiskSettings settings)
{
    private const int MaxScore = 100;

    /// <summary>
    /// Weighs the signals of one window and returns the assessment. fileSignals are the signals about single files, activitySignals the
    /// rate-of-activity signals. Passing nothing gives RiskAssessment.Empty.
    /// </summary>
    public RiskAssessment Assess(IEnumerable<DetectionSignal> fileSignals, IEnumerable<FileActivitySignal> activitySignals)
    {
        var known = fileSignals.Where(s => IndicatorOf(s) is not null).OrderBy(s => s.DetectedAt).ToList();
        var activity = activitySignals.OrderBy(s => s.DetectedAt).ThenBy(s => s.DistinctFiles).LastOrDefault();

        if (known.Count == 0 && activity is null)
        {
            return RiskAssessment.Empty;
        }

        // Step 1: one identity per file, where a rename joins the old and the new path.
        var files = new FileIdentities();
        foreach (var signal in known)
        {
            files.Add(signal.Path, signal.OldPath);
        }

        var rootsByType = new Dictionary<IndicatorType, HashSet<int>>();
        var shownPath = new Dictionary<int, string>();
        foreach (var signal in known) // in time order, so the last path of a file wins
        {
            var root = files.RootOf(signal.Path);
            var type = IndicatorOf(signal)!.Value;

            if (!rootsByType.TryGetValue(type, out var roots))
            {
                rootsByType[type] = roots = [];
            }

            roots.Add(root);
            shownPath[root] = signal.Path;
        }

        // Step 2: points per type.
        var weights = settings.Weights;
        var indicators = new List<IndicatorEvidence>();
        AddFileIndicator(indicators, rootsByType, IndicatorType.EntropyIncrease, weights.EntropyIncrease, settings.EntropyIncreaseFilesForFullWeight, "Entropy increase on");
        AddFileIndicator(indicators, rootsByType, IndicatorType.SuspiciousSuffix, weights.SuspiciousSuffix, settings.SuspiciousSuffixFilesForFullWeight, "Suspicious suffix on");
        AddFileIndicator(indicators, rootsByType, IndicatorType.RansomNote, weights.RansomNote, 1, "Ransom-note-like file name:");
        AddFileIndicator(indicators, rootsByType, IndicatorType.Canary, weights.Canary, 1, "Canary file touched:");

        if (activity is not null)
        {
            indicators.Add(new IndicatorEvidence(
                IndicatorType.ChangeRate,
                activity.DistinctFiles,
                weights.ChangeRate,
                weights.ChangeRate,
                $"Change rate: {activity.DistinctFiles} files in {FileActivityRule.DescribeWindow(activity.Window)} (limit {activity.Threshold})"));
        }

        indicators = [.. indicators.OrderByDescending(i => i.Points).ThenBy(i => i.Type)];

        // Step 3: score and severity.
        var score = Math.Min(MaxScore, indicators.Sum(i => i.Points));
        var affectedFiles = shownPath.Values.Order(StringComparer.OrdinalIgnoreCase).ToList();

        return new RiskAssessment(score, SeverityOf(score), indicators, affectedFiles);
    }

    private Severity? SeverityOf(int score)
    {
        var thresholds = settings.Thresholds;

        if (score >= thresholds.Critical)
        {
            return Severity.Critical;
        }

        if (score >= thresholds.Warning)
        {
            return Severity.Warning;
        }

        return score >= thresholds.Info ? Severity.Info : null;
    }

    private static IndicatorType? IndicatorOf(DetectionSignal signal) => signal switch
    {
        EntropyIncreaseSignal => IndicatorType.EntropyIncrease,
        SuspiciousSuffixSignal => IndicatorType.SuspiciousSuffix,
        RansomNoteSignal => IndicatorType.RansomNote,
        CanarySignal => IndicatorType.Canary,
        _ => null,
    };

    private static void AddFileIndicator(
        List<IndicatorEvidence> indicators,
        Dictionary<IndicatorType, HashSet<int>> rootsByType,
        IndicatorType type,
        int weight,
        int filesForFullWeight,
        string description)
    {
        if (!rootsByType.TryGetValue(type, out var roots))
        {
            return;
        }

        var count = roots.Count;
        var share = Math.Min(1.0, (double)count / filesForFullWeight);
        var points = (int)Math.Round(weight * share, MidpointRounding.AwayFromZero);
        var files = count == 1 ? "1 file" : $"{count} files";

        indicators.Add(new IndicatorEvidence(type, count, points, weight, $"{description} {files}"));
    }

    /// <summary>
    /// Gives every file one identity: paths that were linked by a rename (directly or through several renames) share a root.
    /// </summary>
    private sealed class FileIdentities
    {
        private readonly Dictionary<string, int> _idOfPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<int> _parent = [];

        public void Add(string path, string? oldPath)
        {
            var id = IdOf(path);

            if (oldPath is not null)
            {
                var oldRoot = Find(IdOf(oldPath));
                _parent[oldRoot] = Find(id);
            }
        }

        public int RootOf(string path) => Find(IdOf(path));

        private int IdOf(string path)
        {
            if (!_idOfPath.TryGetValue(path, out var id))
            {
                id = _parent.Count;
                _idOfPath[path] = id;
                _parent.Add(id);
            }

            return id;
        }

        private int Find(int id)
        {
            while (_parent[id] != id)
            {
                _parent[id] = _parent[_parent[id]];
                id = _parent[id];
            }

            return id;
        }
    }
}
