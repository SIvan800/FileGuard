namespace FileGuard.Core.Models;

/// <summary>
/// Where a request to look at a path came from. The two sources are served from separate lanes of AnalysisQueue,
/// so the slow, bulk work of a scan can never delay the analysis of what is happening right now.
/// </summary>
public enum AnalysisSource
{
    /// <summary>
    /// The file system watcher noticed an event (or this is a retry of such a request).
    /// </summary>
    Live,

    /// <summary>
    /// A reconciliation scan found a difference or wants a file re-checked.
    /// </summary>
    Scan,
}
