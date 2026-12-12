using FileGuard.Core.Models;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The second queue of the monitoring pipeline: the list of paths the analyzer still has to look at.
/// It does three jobs. It merges: a file saved ten times in a second is one entry, not ten, because the analyzer looks at the file
/// as it is now and a second look would see the same thing. It prioritises: it has a live lane (watcher events and their retries)
/// and a scan lane (paths found by reconciliation scans), and the live lane is always served first, so a scan of thousands of files
/// can never delay the analysis of what is happening right now. And it delays: a file that was locked is put back with a "not before" time,
/// so waiting for one file never blocks the others.
/// A path leaves the queue when the analyzer takes it, so an event that arrives while the file is being analysed queues it again.
/// </summary>
public sealed class AnalysisQueue(TimeProvider timeProvider)
{
    private sealed class Entry(AnalysisRequest request)
    {
        public AnalysisRequest Request { get; set; } = request;

        public bool Delayed { get; set; }

        public int Version { get; set; }
    }

    private sealed class Lane
    {
        public Dictionary<string, Entry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Queue<string> Ready { get; } = new();

        public PriorityQueue<(string Path, int Version), DateTimeOffset> Delayed { get; } = new();
    }

    private readonly object _gate = new();
    private readonly Lane _live = new();
    private readonly Lane _scan = new();
    private TaskCompletionSource? _signal;
    private int _nextVersion;

    /// <summary>
    /// How many paths are waiting, ready or delayed, in both lanes.
    /// </summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _live.Entries.Count + _scan.Entries.Count;
            }
        }
    }

    /// <summary>
    /// Adds a request for the path. If the path is already waiting in the same lane the two are merged, and a request that was waiting for a retry
    /// becomes ready at once, because a new event means there is fresh information about the file.
    /// </summary>
    public void Enqueue(AnalysisRequest request)
    {
        lock (_gate)
        {
            var lane = LaneOf(request.Source);

            if (lane.Entries.TryGetValue(request.Path, out var entry))
            {
                entry.Request = request with { OldPath = request.OldPath ?? entry.Request.OldPath };

                if (entry.Delayed)
                {
                    entry.Delayed = false;
                    entry.Version = ++_nextVersion;
                    lane.Ready.Enqueue(request.Path);
                }
            }
            else
            {
                lane.Entries[request.Path] = new Entry(request);
                lane.Ready.Enqueue(request.Path);
            }

            WakeReader();
        }
    }

    /// <summary>
    /// Puts a request back to be handled after the given delay (used when a file was locked or still changing).
    /// If the path was queued again in the meantime by a newer event, that newer request already covers it and nothing is added.
    /// </summary>
    public void ScheduleRetry(AnalysisRequest request, TimeSpan delay)
    {
        lock (_gate)
        {
            var lane = LaneOf(request.Source);
            if (lane.Entries.ContainsKey(request.Path))
            {
                return;
            }

            var version = ++_nextVersion;
            lane.Entries[request.Path] = new Entry(request) { Delayed = true, Version = version };
            lane.Delayed.Enqueue((request.Path, version), timeProvider.GetUtcNow() + delay);
            WakeReader();
        }
    }

    /// <summary>
    /// Waits for the next request that is due and returns it. The live lane is served before the scan lane.
    /// </summary>
    public async ValueTask<AnalysisRequest> DequeueAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task signal;
            TimeSpan? waitForDelayed;

            lock (_gate)
            {
                if (TryTakeReady(out var request))
                {
                    return request;
                }

                _signal ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                signal = _signal.Task;
                waitForDelayed = TimeUntilNextDelayed();
            }

            if (waitForDelayed is null)
            {
                await signal.WaitAsync(cancellationToken);
            }
            else
            {
                using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delay = Task.Delay(waitForDelayed.Value, timeProvider, delayCancellation.Token);
                await Task.WhenAny(signal, delay);
                await delayCancellation.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    private Lane LaneOf(AnalysisSource source) => source == AnalysisSource.Live ? _live : _scan;

    private void WakeReader()
    {
        _signal?.TrySetResult();
        _signal = null;
    }

    private bool TryTakeReady(out AnalysisRequest request)
    {
        var now = timeProvider.GetUtcNow();
        PromoteDue(_live, now);
        PromoteDue(_scan, now);

        foreach (var lane in new[] { _live, _scan })
        {
            while (lane.Ready.TryDequeue(out var path))
            {
                if (lane.Entries.TryGetValue(path, out var entry) && !entry.Delayed)
                {
                    lane.Entries.Remove(path);
                    request = entry.Request;
                    return true;
                }
            }
        }

        request = null!;
        return false;
    }

    // Moves the delayed entries whose time has come to the ready queue. Records that were replaced by a newer event are recognised by their version and skipped.
    private static void PromoteDue(Lane lane, DateTimeOffset now)
    {
        while (lane.Delayed.TryPeek(out var item, out var due) && due <= now)
        {
            lane.Delayed.Dequeue();

            if (lane.Entries.TryGetValue(item.Path, out var entry) && entry.Delayed && entry.Version == item.Version)
            {
                entry.Delayed = false;
                lane.Ready.Enqueue(item.Path);
            }
        }
    }

    private TimeSpan? TimeUntilNextDelayed()
    {
        DateTimeOffset? earliest = null;

        foreach (var lane in new[] { _live, _scan })
        {
            if (lane.Delayed.TryPeek(out _, out var due) && (earliest is null || due < earliest))
            {
                earliest = due;
            }
        }

        if (earliest is null)
        {
            return null;
        }

        var wait = earliest.Value - timeProvider.GetUtcNow();
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }
}
