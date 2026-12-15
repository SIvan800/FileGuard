using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Detection;

/// <summary>
/// The component that answers "is the rate of file activity abnormal?". It looks at every file system event from all the monitored directories
/// together (it is global, not per directory) and keeps one SlidingWindow per configured rule, by default a short one (10 seconds)
/// for fast bursts and a long one (5 minutes) for slow activity. Each window has its own limit, and crossing the limit of either one
/// is enough to raise a FileActivitySignal.
/// EventDispatcher feeds it from the first moment an event arrives, before any file is read, so a burst is noticed even when
/// the analysis of the files is still catching up. Only live events from the watcher are counted, not the findings of a scan,
/// because a startup scan that finds harmless edits made while FileGuard was off must not look like an attack.
/// A signal is raised once when a window's count reaches its limit, and not again until the count has fallen below the limit,
/// so a long attack does not produce thousands of identical messages. Time comes from the events, so the window moves on only when events arrive.
/// For calibrating the limits it logs, at Debug level, every new highest count seen in each window.
/// It is called from one place only (EventDispatcher's loop), but its operations are locked so it is safe to read from elsewhere.
/// </summary>
public sealed class FileActivityMonitor
{
    /// <summary>
    /// The most example paths a signal carries.
    /// </summary>
    public const int MaxSamplePaths = 50;

    private sealed class Tracked(FileActivityRule rule)
    {
        public FileActivityRule Rule { get; } = rule;

        public SlidingWindow Window { get; } = new(rule.Window);

        // True while a new signal may be raised: the count is below the limit, or no signal was raised since it was last below.
        public bool Armed { get; set; } = true;

        public int PeakFiles { get; set; }
    }

    private readonly object _gate = new();
    private readonly List<Tracked> _tracked;
    private readonly ILogger<FileActivityMonitor> _logger;

    public FileActivityMonitor(FileGuardSettings settings, ILogger<FileActivityMonitor> logger)
    {
        _logger = logger;
        _tracked = [.. settings.FileActivity.EffectiveRules.Select(rule => new Tracked(rule))];
    }

    /// <summary>
    /// Counts one event in every window and returns the signals it caused, if any (usually none).
    /// </summary>
    public IReadOnlyList<FileActivitySignal> Record(FileSystemEvent fileSystemEvent)
    {
        List<FileActivitySignal>? signals = null;

        lock (_gate)
        {
            foreach (var tracked in _tracked)
            {
                var window = tracked.Window;
                window.Add(fileSystemEvent.Type, fileSystemEvent.Path, fileSystemEvent.Timestamp);
                var files = window.DistinctFiles;

                if (files > tracked.PeakFiles)
                {
                    tracked.PeakFiles = files;
                    LogPeak(window, files);
                }

                if (files < tracked.Rule.Threshold)
                {
                    tracked.Armed = true;
                }
                else if (tracked.Armed)
                {
                    tracked.Armed = false;
                    signals ??= [];
                    signals.Add(new FileActivitySignal(
                        window.Length,
                        tracked.Rule.Threshold,
                        files,
                        window.FilesByType(),
                        window.SamplePaths(MaxSamplePaths),
                        fileSystemEvent.Timestamp));
                }
            }
        }

        return signals ?? [];
    }

    private void LogPeak(SlidingWindow window, int files)
    {
        if (!_logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _logger.LogDebug(
            "File activity peak in the {Window} window: {Files} different files (Modified {Modified}, Created {Created}, Renamed {Renamed}, Deleted {Deleted}); raw events {Raw} (Modified {RawModified}, Created {RawCreated}, Renamed {RawRenamed}, Deleted {RawDeleted}).",
            FileActivityRule.DescribeWindow(window.Length), files,
            window.FilesWith(FileSystemEventType.Changed), window.FilesWith(FileSystemEventType.Created),
            window.FilesWith(FileSystemEventType.Renamed), window.FilesWith(FileSystemEventType.Deleted),
            window.RawEvents,
            window.RawEventsOf(FileSystemEventType.Changed), window.RawEventsOf(FileSystemEventType.Created),
            window.RawEventsOf(FileSystemEventType.Renamed), window.RawEventsOf(FileSystemEventType.Deleted));
    }
}
