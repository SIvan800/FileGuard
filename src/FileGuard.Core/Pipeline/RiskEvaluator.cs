using FileGuard.Core.Detection;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The memory and the judgment of the risk score. RiskScorer is the calculator (a pure formula); the evaluator is the one who keeps the notebook:
/// it holds the signals of all five types from the last few minutes, asks the scorer to weigh them together, and decides whether the user
/// should be told. This is what lets evidence from different detectors combine: an entropy signal now, a suffix signal a minute later and a
/// rate signal after that are all in the same list, so the third one can lift the assessment even though no single one would.
/// Time comes from the signals themselves (the newest signal's time is "now"), never from a clock, so tests can feed it any timeline.
/// The assessment is recalculated each time signals arrive; it does not run on a timer. In the running program the evaluator reads
/// SignalQueue in batches (everything that is waiting, then one recalculation), so a burst of thousands of signals costs one calculation per batch.
/// An incident starts with the first assessment that reaches Info. An alert is published when the incident opens and whenever its severity rises;
/// the same or a lower severity is not announced again, which keeps an attack from producing thousands of alerts. The incident is over when no
/// signal has arrived for longer than the window, and the next signal then starts a new one. Without a timer this is noticed only when that next
/// signal arrives, and the end of an incident is not announced; both are known limits of this first version.
/// Signals about the same file and type are kept once (the newest), so a file that is modified a hundred times is one entry.
/// The loop (RunAsync) is the only one that adds signals and evaluates, but the user can ask for the current score at any moment (Snapshot, from the
/// S key), so the notebook is guarded by a lock. Every alert goes to all registered sinks; a sink that fails is logged and does not stop the others.
/// When the score changes without an alert (for example from 20 to 40 while still Info) the registered score observers are told, so the user sees
/// the score move even though the severity did not.
/// </summary>
public sealed class RiskEvaluator(
    SignalQueue queue,
    RiskScorer scorer,
    RiskSettings settings,
    IEnumerable<IAlertSink> sinks,
    ILogger<RiskEvaluator> logger,
    IEnumerable<IScoreObserver>? scoreObservers = null)
{
    private const int MaxBatchSize = 1000;

    private readonly object _gate = new();
    private readonly List<IScoreObserver> _scoreObservers = [.. scoreObservers ?? []];
    private readonly Dictionary<string, DetectionSignal> _fileSignals = new(StringComparer.Ordinal);
    private readonly List<FileActivitySignal> _activitySignals = [];
    private DateTimeOffset? _latest;
    private Severity? _alerted;
    private int _lastScore;

    /// <summary>
    /// Records a signal about a single file. It does not recalculate; call Evaluate after adding.
    /// </summary>
    public void Add(DetectionSignal signal)
    {
        lock (_gate)
        {
            Observe(signal.DetectedAt);

            var key = $"{signal.GetType().Name}|{signal.Path.ToUpperInvariant()}|{signal.OldPath?.ToUpperInvariant()}";

            if (!_fileSignals.TryGetValue(key, out var existing) || existing.DetectedAt <= signal.DetectedAt)
            {
                _fileSignals[key] = signal;
            }
        }
    }

    /// <summary>
    /// Records a rate-of-activity signal. It does not recalculate; call Evaluate after adding.
    /// </summary>
    public void Add(FileActivitySignal signal)
    {
        lock (_gate)
        {
            Observe(signal.DetectedAt);
            _activitySignals.Add(signal);
        }
    }

    /// <summary>
    /// The assessment as it is at the given moment: what is still inside the window counted back from that moment, weighed together.
    /// It changes nothing, so asking never affects alerts. Because the evaluator has no timer, this is also how the score is seen to fall
    /// after the evidence has aged out, which Evaluate only notices when the next signal arrives.
    /// </summary>
    public RiskAssessment Snapshot(DateTimeOffset now)
    {
        lock (_gate)
        {
            var cutoff = now - settings.Window;

            return scorer.Assess(
                _fileSignals.Values.Where(signal => signal.DetectedAt >= cutoff).ToList(),
                _activitySignals.Where(signal => signal.DetectedAt >= cutoff).ToList());
        }
    }

    /// <summary>
    /// Forgets what is older than the window, weighs the rest, and returns an alert when the incident opens or its severity rises;
    /// otherwise returns null.
    /// </summary>
    public Alert? Evaluate()
    {
        lock (_gate)
        {
            if (_latest is not { } now)
            {
                return null;
            }

            var cutoff = now - settings.Window;
            foreach (var key in _fileSignals.Where(pair => pair.Value.DetectedAt < cutoff).Select(pair => pair.Key).ToList())
            {
                _fileSignals.Remove(key);
            }

            _activitySignals.RemoveAll(signal => signal.DetectedAt < cutoff);

            var assessment = scorer.Assess(_fileSignals.Values, _activitySignals);

            if (assessment.Severity is not { } severity || (_alerted is { } alerted && severity <= alerted))
            {
                NotifyScoreChange(assessment);
                return null;
            }

            _alerted = severity;
            _lastScore = assessment.Score;
            return new Alert(now, severity, assessment);
        }
    }

    /// <summary>
    /// Tells the score observers that the score moved, unless it is a change nobody needs to hear about: the score is below the Info threshold
    /// and was below it before too.
    /// </summary>
    private void NotifyScoreChange(RiskAssessment assessment)
    {
        var previous = _lastScore;
        if (assessment.Score == previous)
        {
            return;
        }

        _lastScore = assessment.Score;

        if (assessment.Severity is null && previous < settings.Thresholds.Info)
        {
            return;
        }

        foreach (var observer in _scoreObservers)
        {
            try
            {
                observer.ScoreChanged(previous, assessment.Score, assessment.Severity);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The score observer {Observer} failed.", observer.GetType().Name);
            }
        }
    }

    /// <summary>
    /// The evaluator's loop: reads whatever signals are waiting, recalculates once, and publishes the alert if there is one,
    /// until FileGuard is stopped. A problem in one round is logged and the loop carries on.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var reader = queue.Reader;

        try
        {
            while (await reader.WaitToReadAsync(cancellationToken))
            {
                try
                {
                    var taken = 0;
                    while (taken < MaxBatchSize && reader.TryRead(out var item))
                    {
                        taken++;
                        switch (item)
                        {
                            case DetectionSignal signal:
                                Add(signal);
                                break;
                            case FileActivitySignal signal:
                                Add(signal);
                                break;
                        }
                    }

                    if (Evaluate() is { } alert)
                    {
                        await PublishAsync(alert, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Weighing the evidence failed; the next signal will trigger a new attempt.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
    }

    private async Task PublishAsync(Alert alert, CancellationToken cancellationToken)
    {
        foreach (var sink in sinks)
        {
            try
            {
                await sink.PublishAsync(alert, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The alert output {Sink} failed to deliver a {Severity} alert.", sink.GetType().Name, alert.Severity);
            }
        }
    }

    /// <summary>
    /// Keeps track of the newest signal time, and starts a new incident when the silence before this signal was longer than the window,
    /// because by then everything from the old incident has expired.
    /// </summary>
    private void Observe(DateTimeOffset time)
    {
        if (_latest is { } latest)
        {
            if (time - latest > settings.Window)
            {
                _alerted = null;
                _lastScore = 0;
            }

            if (time > latest)
            {
                _latest = time;
            }
        }
        else
        {
            _latest = time;
        }
    }
}
