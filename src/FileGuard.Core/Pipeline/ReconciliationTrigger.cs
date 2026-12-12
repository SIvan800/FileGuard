using System.Threading.Channels;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The single doorbell for scan requests. Anything that suspects FileGuard has missed something
/// (a timer, the watcher, a full queue, the analyzer) calls Request with the reason, and the scan loop of ReconciliationService
/// waits on it. Requests made close together are merged into one wake-up that remembers all the reasons.
/// A request can never be lost: the reason is recorded before the bell rings, and the loop clears the reasons only after it has taken the ring,
/// so a request made while a scan is running simply rings again and causes one more scan afterwards.
/// </summary>
public sealed class ReconciliationTrigger
{
    // Capacity 1 and DropWrite: ringing an already ringing bell does nothing, which is exactly the merging we want.
    private readonly Channel<byte> _doorbell = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    private int _pendingReasons;

    /// <summary>
    /// Asks for a scan. It never blocks and never throws, so it is safe to call from the watcher's callback threads.
    /// </summary>
    public void Request(ScanReasons reasons)
    {
        Interlocked.Or(ref _pendingReasons, (int)reasons);
        _doorbell.Writer.TryWrite(0);
    }

    /// <summary>
    /// Waits until a scan is requested and returns all the reasons collected since the previous call.
    /// </summary>
    public async ValueTask<ScanReasons> WaitAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _doorbell.Reader.ReadAsync(cancellationToken);
            var reasons = (ScanReasons)Interlocked.Exchange(ref _pendingReasons, 0);

            // None means the reasons were already served by a scan that ran after the request was made.
            if (reasons != ScanReasons.None)
            {
                return reasons;
            }
        }
    }
}
