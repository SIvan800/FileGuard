using System.Threading.Channels;
using FileGuard.Core.Models;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The meeting point of all the evidence: the buffer between the places where signals are produced and RiskEvaluator, which weighs them.
/// Signals are produced on two different threads, the rate-of-activity signal by EventDispatcher and the detector signals by
/// FileChangeAnalyzer, and the evaluator keeps one list of everything recent. Instead of letting both threads touch that list (which would
/// need locks, and would make a detector wait for the scoring), each producer only drops its signal here, and a single evaluator loop reads
/// them one after another. This is the same pattern as RawEventQueue and AnalysisQueue.
/// The queue is unbounded on purpose: a signal is small, the number of signals is limited by how fast files can be analysed, and dropping
/// evidence would be worse than holding it for a moment. The queue carries both kinds of signal, so its reader hands out plain objects that
/// RiskEvaluator sorts by type; the two Publish methods are the only way in, so nothing else can be added.
/// </summary>
public sealed class SignalQueue
{
    private readonly Channel<object> _channel = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>
    /// The side that RiskEvaluator reads from.
    /// </summary>
    public ChannelReader<object> Reader => _channel.Reader;

    /// <summary>
    /// Adds a signal about a single file (entropy, suffix, ransom note, canary).
    /// </summary>
    public void Publish(DetectionSignal signal) => _channel.Writer.TryWrite(signal);

    /// <summary>
    /// Adds a rate-of-activity signal.
    /// </summary>
    public void Publish(FileActivitySignal signal) => _channel.Writer.TryWrite(signal);
}
