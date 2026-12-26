using FileGuard.Core.Detection;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Pipeline;

/// <summary>
/// The evaluator's memory and its decisions, tested on synthetic timelines: signals are given the times they would have had,
/// and nothing depends on the real clock. The settings are the shipped ones, a 5-minute window, a weight of 20 for each type of evidence
/// and thresholds 15 (Info), 35 (Warning), 60 (Critical), except that entropy earns its full weight at 5 files and suffix at 3 (the shipped
/// default is one file), so that the gradual growth of the score over several files is what these timelines test.
/// </summary>
public class RiskEvaluatorTests
{
    private readonly RiskSettings _settings = new();
    private readonly SignalQueue _queue = new();
    private readonly CollectingAlertSink _sink = new();
    private readonly ListLogger<RiskEvaluator> _logger = new();
    private readonly ScoreLog _scores = new();
    private readonly RiskEvaluator _evaluator;

    public RiskEvaluatorTests()
    {
        _settings.EntropyIncreaseFilesForFullWeight = 5;
        _settings.SuspiciousSuffixFilesForFullWeight = 3;
        _evaluator = new RiskEvaluator(_queue, new RiskScorer(_settings), _settings, [_sink], _logger, [_scores]);
    }

    private static DateTimeOffset At(int seconds) => Now.AddSeconds(seconds);

    private static string File(int number) => $@"C:\Docs\file{number}.docx";

    private static EntropyIncreaseSignal Entropy(int fileNumber, int seconds = 0) => new(File(fileNumber), At(seconds), 4.0, 7.9);

    private static SuspiciousSuffixSignal Suffix(int fileNumber, int seconds = 0, string? oldPath = null) =>
        new(File(fileNumber) + ".locked", At(seconds), ".locked", ".docx", SuffixRules.OnSuspiciousList, oldPath);

    private static FileActivitySignal Rate(int seconds = 0) =>
        new(TimeSpan.FromSeconds(10), 50, 60, new Dictionary<FileSystemEventType, int>(), [], At(seconds));

    // Adds the signals and evaluates once, like one round of the loop.
    private Alert? Feed(params DetectionSignal[] signals)
    {
        foreach (var signal in signals)
        {
            _evaluator.Add(signal);
        }

        return _evaluator.Evaluate();
    }

    private static DetectionSignal[] EntropyOnFiles(int count, int firstNumber = 1, int seconds = 0) =>
        [.. Enumerable.Range(firstNumber, count).Select(n => (DetectionSignal)Entropy(n, seconds))];

    private static DetectionSignal[] SuffixOnFiles(int count, int firstNumber = 1, int seconds = 0) =>
        [.. Enumerable.Range(firstNumber, count).Select(n => (DetectionSignal)Suffix(n, seconds))];

    // ---- when alerts are published

    [Fact]
    public void NothingHappened_NoAlert()
    {
        Assert.Null(_evaluator.Evaluate());
    }

    [Fact]
    public void ScoreBelowInfo_GivesNoAlert()
    {
        Assert.Null(Feed(EntropyOnFiles(3))); // 12 points
    }

    [Fact]
    public void TheFirstScoreThatReachesInfo_OpensTheIncident_WithTheTimeOfTheSignals()
    {
        var alert = Feed(EntropyOnFiles(5, seconds: 7));

        Assert.NotNull(alert);
        Assert.Equal(Severity.Info, alert.Severity);
        Assert.Equal(At(7), alert.Time);
        Assert.Equal(20, alert.Assessment.Score);
        Assert.Equal(5, alert.Assessment.AffectedFiles.Count);
    }

    [Fact]
    public void TheSameSeverityAgain_IsNotAnnouncedAgain_EvenWhenMoreFilesArrive()
    {
        Assert.NotNull(Feed(EntropyOnFiles(5)));

        Assert.Null(Feed(EntropyOnFiles(100, firstNumber: 6, seconds: 5))); // the entropy points are already at their maximum
        Assert.Null(_evaluator.Evaluate());
    }

    [Fact]
    public void WhenTheSeverityRises_ANewAlertIsPublished_EachTimeItRises()
    {
        Assert.Equal(Severity.Info, Feed(EntropyOnFiles(5, seconds: 0))!.Severity); // 20
        Assert.Equal(Severity.Warning, Feed(SuffixOnFiles(3, seconds: 10))!.Severity); // 40

        _evaluator.Add(Rate(seconds: 20));
        var critical = _evaluator.Evaluate();

        Assert.Equal(Severity.Critical, critical!.Severity); // 60
        Assert.Equal(60, critical.Assessment.Score);
        Assert.Null(Feed(EntropyOnFiles(10, firstNumber: 50, seconds: 30))); // already critical
    }

    // Opens an incident at Critical: a rate signal (20), entropy on five files (20) and a suffix on three others (20), all at the same moment.
    private Alert OpenCriticalIncident()
    {
        _evaluator.Add(Rate());
        var alert = Feed([.. EntropyOnFiles(5), .. SuffixOnFiles(3)]);

        Assert.Equal(Severity.Critical, alert!.Severity);
        Assert.Equal(60, alert.Assessment.Score);
        return alert;
    }

    [Fact]
    public void ASeverityThatFalls_IsNotAnnounced()
    {
        OpenCriticalIncident();

        // A signal at 200 s keeps the incident open (the silence stays shorter than the window). At 400 s everything from the start has
        // expired, so what is left is far weaker than Critical, and nothing is announced.
        Assert.Null(Feed(Suffix(30, seconds: 200)));
        Assert.Null(Feed(Suffix(31, seconds: 400)));
    }

    // ---- evidence from several detectors is remembered and combined

    [Fact]
    public void SignalsOfDifferentTypesAndTimes_AreCombined()
    {
        Assert.Null(Feed(EntropyOnFiles(3, seconds: 0))); // 12 points
        Assert.Equal(Severity.Info, Feed(Entropy(4, seconds: 30))!.Severity); // 16

        var warning = Feed(SuffixOnFiles(3, seconds: 90)); // 16 + 20

        Assert.Equal(Severity.Warning, warning!.Severity);
        Assert.Equal(36, warning.Assessment.Score);
    }

    [Fact]
    public void ARateSignalAndAFileSignal_AreCombined()
    {
        _evaluator.Add(Rate(seconds: 0));
        Assert.Equal(Severity.Info, _evaluator.Evaluate()!.Severity); // 20

        var alert = Feed(new CanarySignal(@"C:\Docs\Important-Notes.txt", At(5), ChangeType.Deleted, null)); // + 20

        Assert.Equal(Severity.Warning, alert!.Severity);
        Assert.Equal(40, alert.Assessment.Score);
    }

    [Fact]
    public void AFileThatWasEncryptedAndThenRenamed_IsOneFileEvenAcrossSeparateRounds()
    {
        for (var n = 1; n <= 4; n++)
        {
            Feed(Entropy(n, seconds: n)); // 4 files: 16 points, which opens an Info incident
        }

        // The suffix signals carry the old path, so the files are not counted a second time.
        var alert = Feed([.. Enumerable.Range(1, 4).Select(n => (DetectionSignal)Suffix(n, seconds: 10 + n, oldPath: File(n)))]);

        Assert.Equal(Severity.Warning, alert!.Severity); // 16 + 20
        Assert.Equal(4, alert.Assessment.AffectedFiles.Count);
        Assert.Equal(4, alert.Assessment.Indicators.Single(i => i.Type == IndicatorType.EntropyIncrease).DistinctFiles);
    }

    [Fact]
    public void ManySignalsOnTheSameFile_AreKeptOnce()
    {
        for (var i = 0; i < 200; i++)
        {
            Assert.Null(Feed(Entropy(1, seconds: i % 60))); // always one file, 4 points
        }
    }

    // ---- the window

    [Fact]
    public void EvidenceOlderThanTheWindow_IsForgotten()
    {
        Assert.Null(Feed(EntropyOnFiles(3, seconds: 0))); // 12 points

        // The fourth file comes 5.5 minutes after the first three: they have expired, so only one file is left.
        Assert.Null(Feed(Entropy(4, seconds: 330)));
    }

    [Fact]
    public void EvidenceInsideTheWindow_StillCounts()
    {
        Assert.Null(Feed(EntropyOnFiles(3, seconds: 0)));

        Assert.NotNull(Feed(Entropy(4, seconds: 290))); // 16 points
    }

    [Fact]
    public void TheWindowIsMeasuredFromTheNewestSignal_NotFromTheClock()
    {
        _settings.Window = TimeSpan.FromSeconds(10);
        Assert.Null(Feed(EntropyOnFiles(3, seconds: 0)));

        Assert.Null(Feed(Entropy(4, seconds: 11))); // the first three have expired
        Assert.NotNull(Feed(EntropyOnFiles(3, firstNumber: 5, seconds: 12))); // files 4, 5, 6 and 7: 16 points
    }

    [Fact]
    public void WhenNothingArrivesForLongerThanTheWindow_TheNextSignalStartsANewIncident()
    {
        OpenCriticalIncident();

        // Ten minutes of silence, then a small new burst. It would be hidden by the old Critical if the incident were still open.
        var alert = Feed(EntropyOnFiles(5, firstNumber: 100, seconds: 600));

        Assert.Equal(Severity.Info, alert!.Severity);
        Assert.Equal(5, alert.Assessment.AffectedFiles.Count); // none of the old files is left in it
    }

    [Fact]
    public void ASmallerGapThanTheWindow_KeepsTheIncidentOpen()
    {
        OpenCriticalIncident();

        Assert.Null(Feed(EntropyOnFiles(5, firstNumber: 100, seconds: 250)));
    }

    [Fact]
    public void SignalsThatArriveOutOfOrder_AreHandledByTheirOwnTimes()
    {
        Assert.Null(Feed(Entropy(1, seconds: 100), Entropy(2, seconds: 0), Entropy(3, seconds: 50))); // 12 points

        // A late signal that is still inside the window counts.
        Assert.NotNull(Feed(Entropy(4, seconds: 20)));
    }

    [Fact]
    public void AnOldLateSignal_IsDroppedAtOnce()
    {
        Assert.Null(Feed(EntropyOnFiles(3, seconds: 1000)));

        Assert.Null(Feed(Entropy(4, seconds: 0))); // 1000 s older than the newest signal, far outside the window
    }

    // ---- the loop

    private static (Task Loop, CancellationTokenSource Stop) Start(RiskEvaluator evaluator)
    {
        var stop = new CancellationTokenSource();
        return (Task.Run(() => evaluator.RunAsync(stop.Token)), stop);
    }

    [Fact]
    public async Task TheLoop_ReadsTheQueue_AndPublishesTheAlertToTheSink()
    {
        var (loop, stop) = Start(_evaluator);

        foreach (var signal in EntropyOnFiles(5))
        {
            _queue.Publish(signal);
        }

        await Wait.UntilAsync(() => _sink.Alerts.Count == 1);
        Assert.Equal(Severity.Info, _sink.Alerts[0].Severity);

        await stop.CancelAsync();
        await loop.WaitAsync(Wait.Limit); // stopping is not an error
    }

    [Fact]
    public async Task SignalsThatAreWaitingTogether_AreWeighedTogether_AndGiveOneAlert()
    {
        // Everything is in the queue before the loop starts. Weighed one by one this would be Info, then Warning, then Critical;
        // weighed as one batch it is a single Critical alert.
        foreach (var signal in EntropyOnFiles(5))
        {
            _queue.Publish(signal);
        }

        foreach (var signal in SuffixOnFiles(3, firstNumber: 20))
        {
            _queue.Publish(signal);
        }

        _queue.Publish(Rate());

        var (loop, stop) = Start(_evaluator);
        await Wait.UntilAsync(() => _sink.Alerts.Count >= 1);
        await Task.Delay(200);

        var alert = Assert.Single(_sink.Alerts);
        Assert.Equal(Severity.Critical, alert.Severity);

        await stop.CancelAsync();
        await loop.WaitAsync(Wait.Limit);
    }

    [Fact]
    public async Task ASinkThatFails_IsLogged_AndTheOtherSinksStillGetTheAlert()
    {
        var broken = new CollectingAlertSink { Fails = true };
        var working = new CollectingAlertSink();
        var evaluator = new RiskEvaluator(_queue, new RiskScorer(_settings), _settings, [broken, working], _logger);
        var (loop, stop) = Start(evaluator);

        foreach (var signal in EntropyOnFiles(5))
        {
            _queue.Publish(signal);
        }

        await Wait.UntilAsync(() => working.Alerts.Count == 1);
        Assert.Contains(_logger.Messages, m => m.StartsWith("Error") && m.Contains(nameof(CollectingAlertSink)) && m.Contains("Info"));

        await stop.CancelAsync();
        await loop.WaitAsync(Wait.Limit);
    }

    [Fact]
    public async Task ARoundThatFails_IsLogged_AndTheLoopKeepsRunning()
    {
        // A signal without a path cannot be recorded, so the round that contains it fails.
        var (loop, stop) = Start(_evaluator);

        _queue.Publish(new EntropyIncreaseSignal(null!, At(0), 4.0, 7.9));
        await Wait.UntilAsync(() => _logger.Messages.Any(m => m.StartsWith("Error") && m.Contains("Weighing the evidence failed")));

        foreach (var signal in EntropyOnFiles(5, firstNumber: 10))
        {
            _queue.Publish(signal);
        }

        await Wait.UntilAsync(() => _sink.Alerts.Count == 1);

        await stop.CancelAsync();
        await loop.WaitAsync(Wait.Limit);
    }

    // ---- the score moving without an alert, and the score on request

    private Alert? FeedRate()
    {
        _evaluator.Add(Rate());
        return _evaluator.Evaluate();
    }

    private sealed class ScoreLog : IScoreObserver
    {
        public List<(int Previous, int New, Severity? Severity)> Changes { get; } = [];

        public void ScoreChanged(int previousScore, int newScore, Severity? severity) => Changes.Add((previousScore, newScore, severity));
    }

    [Fact]
    public void AScoreThatRisesInsideTheSameSeverity_IsReportedToTheObservers_WithoutANewAlert()
    {
        Assert.Equal(Severity.Info, FeedRate()!.Severity); // 20, announced by the alert itself
        Assert.Empty(_scores.Changes);

        Assert.Null(Feed(Entropy(1))); // + 4: still Info, so no alert

        var change = Assert.Single(_scores.Changes);
        Assert.Equal(20, change.Previous);
        Assert.Equal(24, change.New);
        Assert.Equal(Severity.Info, change.Severity);
    }

    [Fact]
    public void ScoresBelowInfo_AreNotReported()
    {
        Assert.Null(Feed(Entropy(1))); // 4

        Assert.Empty(_scores.Changes);
    }

    [Fact]
    public void AnAlert_IsNotAlsoReportedAsAScoreChange()
    {
        FeedRate();
        Feed(new CanarySignal(@"C:\Docs\Important-Notes.txt", At(5), ChangeType.Deleted, null)); // 40, Warning alert

        Assert.Empty(_scores.Changes);
    }

    [Fact]
    public void Snapshot_ShowsTheScoreAtTheGivenMoment_AndForgetsEvidenceOlderThanTheWindow()
    {
        FeedRate();

        Assert.Equal(20, _evaluator.Snapshot(At(10)).Score);
        Assert.Equal(0, _evaluator.Snapshot(At(10) + _settings.Window).Score);
    }

    [Fact]
    public void Snapshot_ChangesNothing()
    {
        FeedRate();
        _evaluator.Snapshot(At(10) + _settings.Window);

        Assert.Equal(20, _evaluator.Snapshot(At(10)).Score);
    }
}
