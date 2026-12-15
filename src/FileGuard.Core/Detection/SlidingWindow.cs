using FileGuard.Core.Models;

namespace FileGuard.Core.Detection;

/// <summary>
/// A counter of recent file activity for one length of time, for example "the last 10 seconds". It is the building block of
/// FileActivityMonitor, which keeps one window per configured length. It only counts; deciding what is too much is the monitor's job.
/// It counts different files, not events: one save of a document produces several events on several paths, so counting events would make
/// ordinary saving look like a burst. Each file therefore has a single entry, which remembers which types of activity it has had
/// (created, modified, deleted, renamed). Repeating a type on the same file changes nothing, and a new type on a known file raises that type's
/// count but not the number of files. A rename is counted under the new path.
/// An entry leaves the window one window length after the file was first seen. Time comes from the events themselves, never from a clock,
/// so the window is exact and can be tested with made-up timestamps. For comparison and calibration it also counts raw events.
/// It is not thread-safe: FileActivityMonitor uses it from one place at a time.
/// </summary>
public sealed class SlidingWindow(TimeSpan length)
{
    private const int TypeCount = 4;

    private sealed class Entry(DateTimeOffset firstSeen)
    {
        // When was the first appearance of this file in the window
        public DateTimeOffset FirstSeen { get; } = firstSeen;

        // One bit per type of activity seen on this file (using bit mask)
        public int TypesSeen { get; set; }
    }

    // The key is a file path, the value is the entry for that file.
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    // This queue is used to expire entries in the window - the oldest file is at the front
    private readonly Queue<(string Path, DateTimeOffset FirstSeen)> _filesByAge = new();
    // This queue saves raw data - each for one event
    private readonly Queue<(DateTimeOffset Time, FileSystemEventType Type)> _rawEvents = new();
    // This array is used to count how many files had each type of activity
    private readonly int[] _filesByType = new int[TypeCount];
    // This array is used to count how many raw events of each type happened
    private readonly int[] _rawEventsByType = new int[TypeCount];
    // _latest is updated whenever a newer event arrives, so the window advances only on new events, not continuously with real time.
    private DateTimeOffset _latest = DateTimeOffset.MinValue;

    /// <summary>
    /// How far back the window looks.
    /// </summary>
    public TimeSpan Length { get; } = length;

    /// <summary>
    /// How many different files had activity within the window.
    /// </summary>
    public int DistinctFiles => _entries.Count;

    /// <summary>
    /// How many events happened within the window, counting every event (kept for comparison, not used to detect anything).
    /// </summary>
    public int RawEvents => _rawEvents.Count;

    /// <summary>
    /// How many different files had the given type of activity within the window.
    /// </summary>
    public int FilesWith(FileSystemEventType type) => _filesByType[(int)type];

    /// <summary>
    /// How many events of the given type happened within the window.
    /// </summary>
    public int RawEventsOf(FileSystemEventType type) => _rawEventsByType[(int)type];

    /// <summary>
    /// Records one event. The event's own time moves the window forward; an event that is already older than the window is ignored.
    /// </summary>
    public void Add(FileSystemEventType type, string path, DateTimeOffset time)
    {
        // Events from different watchers can arrive slightly out of order; the window never moves backwards.
        if (time > _latest)
        {
            _latest = time;
        }

        Expire();

        if (time + Length <= _latest)
        {
            return;
        }

        if (!_entries.TryGetValue(path, out var entry))
        {
            entry = new Entry(time);
            _entries[path] = entry;
            _filesByAge.Enqueue((path, time));
        }

        var bit = 1 << (int)type;
        if ((entry.TypesSeen & bit) == 0)
        {
            entry.TypesSeen |= bit;
            _filesByType[(int)type]++;
        }

        _rawEvents.Enqueue((time, type));
        _rawEventsByType[(int)type]++;
    }

    /// <summary>
    /// Returns the files in the window, oldest first, up to the given number. Used as examples in a signal.
    /// </summary>
    public IReadOnlyList<string> SamplePaths(int max) => [.. _filesByAge.Take(max).Select(file => file.Path)];

    /// <summary>
    /// The number of different files per type of activity, for all four types.
    /// </summary>
    public IReadOnlyDictionary<FileSystemEventType, int> FilesByType() =>
        Enum.GetValues<FileSystemEventType>().ToDictionary(type => type, type => _filesByType[(int)type]);

    private void Expire()
    {
        while (_filesByAge.TryPeek(out var oldest) && oldest.FirstSeen + Length <= _latest)
        {
            _filesByAge.Dequeue();

            var entry = _entries[oldest.Path];
            _entries.Remove(oldest.Path);

            for (var type = 0; type < TypeCount; type++)
            {
                if ((entry.TypesSeen & (1 << type)) != 0)
                {
                    _filesByType[type]--;
                }
            }
        }

        while (_rawEvents.TryPeek(out var raw) && raw.Time + Length <= _latest)
        {
            _rawEvents.Dequeue();
            _rawEventsByType[(int)raw.Type]--;
        }
    }
}
