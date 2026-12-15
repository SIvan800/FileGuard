namespace FileGuard.Core.Models;

/// <summary>
/// The evidence FileActivityMonitor produces when the rate of file activity in one time window becomes abnormal:
/// which window, how many different files were touched against the limit, how those files divide by type of activity,
/// and a sample of the paths involved (at most 50). It states facts only; whether it means an attack is decided later,
/// when this signal is weighed together with the other evidence.
/// </summary>
public sealed record FileActivitySignal(
    TimeSpan Window,
    int Threshold,
    int DistinctFiles,
    IReadOnlyDictionary<FileSystemEventType, int> FilesByType,
    IReadOnlyList<string> SamplePaths,
    DateTimeOffset DetectedAt);
