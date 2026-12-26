using FileGuard.Core.Models;

namespace FileGuard.Core.Services;

/// <summary>
/// FileGuard's memory of what every monitored file looked like, and the judge of whether something is a real change.
/// FileChangeAnalyzer shows it what it just read, and it answers with a FileChange or with "nothing to report".
/// It keeps two views. The baseline is the approved snapshot taken at the start; it is never modified here, because only the user may
/// decide that a changed file is acceptable. The last observed state is what FileGuard saw most recently for each path; it starts equal to the baseline.
/// A new read is compared with the last observed state, so an event that repeats something already reported is recognised as a duplicate and ignored,
/// and a file that returns to its baseline content is recognised as restored and not reported again.
/// ReconciliationService also asks it which paths a scan should re-check, so the watcher and the scan end in the same comparison.
/// It is shared by the analyzer and the scan service, so every operation is protected by a lock.
/// </summary>
public sealed class ChangeTracker
{
    private sealed record Known(bool Exists, string? Sha256, long SizeBytes, DateTime LastWriteTimeUtc);

    private readonly object _gate = new();
    private readonly Dictionary<string, BaselineEntry> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Known> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Starts tracking from the given baseline: every file in it is considered to be in its approved state.
    /// </summary>
    public void Load(Baseline baseline)
    {
        lock (_gate)
        {
            _baseline.Clear();
            _known.Clear();

            foreach (var entry in baseline.Entries)
            {
                _baseline[entry.Path] = entry;
                _known[entry.Path] = new Known(true, entry.Sha256, entry.SizeBytes, entry.LastWriteTimeUtc);
            }
        }
    }

    /// <summary>
    /// Takes what the analyzer found for a path, updates the last observed state, and returns the change if there is one.
    /// A successful read of a file means "it exists with this content"; NotFound means "it is gone". Any other status says nothing
    /// about the file and returns null.
    /// </summary>
    /// <param name="path">The path that was read.</param>
    /// <param name="oldPath">The previous path, when the watcher reported a rename to this path.</param>
    /// <param name="result">What the reader found.</param>
    /// <param name="now">The time to stamp the change with.</param>
    public FileChange? Apply(string path, string? oldPath, FileReadResult result, DateTimeOffset now)
    {
        lock (_gate)
        {
            return result.Status switch
            {
                FileReadStatus.Success => ApplyPresent(path, oldPath, result, now),
                FileReadStatus.NotFound => ApplyMissing(path, now),
                _ => null,
            };
        }
    }

    /// <summary>
    /// True when the last thing FileGuard saw at this path is a file that exists. SuffixRenameGrace uses it to see whether
    /// a file that was renamed away has been put back under its original name.
    /// </summary>
    public bool IsPresent(string path)
    {
        lock (_gate)
        {
            return _known.TryGetValue(path, out var known) && known.Exists;
        }
    }

    /// <summary>
    /// True when FileGuard knows of existing files inside the given path, which means the path was a directory.
    /// The analyzer uses it to notice that a directory was removed or renamed, which the watcher reports without listing the files inside.
    /// </summary>
    public bool HasKnownFilesUnder(string directory)
    {
        var prefix = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        lock (_gate)
        {
            return _known.Any(pair => pair.Value.Exists && pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Compares a fresh listing of the monitored directories with what is known, and returns the paths that deserve a closer look:
    /// files that are new, files whose size or modification time differ, and known files that have disappeared.
    /// In full-rehash mode every listed file is returned, so that even a change that kept the size and timestamp is found.
    /// Files inside directories that could not be listed are never reported as missing, because "could not look" is not "gone".
    /// </summary>
    public IReadOnlyList<string> FindPathsToRecheck(FileScanResult scan, bool fullRehash)
    {
        var paths = new List<string>();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            foreach (var file in scan.Files)
            {
                listed.Add(file.Path);

                if (fullRehash
                    || !_known.TryGetValue(file.Path, out var known)
                    || !known.Exists
                    || known.SizeBytes != file.SizeBytes
                    || known.LastWriteTimeUtc != file.LastWriteTimeUtc)
                {
                    paths.Add(file.Path);
                }
            }

            foreach (var (path, known) in _known)
            {
                if (known.Exists && !listed.Contains(path) && !IsInsideAny(path, scan.UnreadableDirectories))
                {
                    paths.Add(path);
                }
            }
        }

        return paths;
    }

    private FileChange? ApplyMissing(string path, DateTimeOffset now)
    {
        if (!_known.TryGetValue(path, out var known) || !known.Exists)
        {
            // Never known (for example a temporary file that came and went) or already reported as gone.
            return null;
        }

        _known[path] = known with { Exists = false };
        return new FileChange(ChangeType.Deleted, path, null, now, null, _baseline.GetValueOrDefault(path));
    }

    private FileChange? ApplyPresent(string path, string? oldPath, FileReadResult result, DateTimeOffset now)
    {
        var fingerprint = result.Fingerprint!;
        var current = new Known(true, fingerprint.Sha256, fingerprint.SizeBytes, result.LastWriteTimeUtc ?? now.UtcDateTime);

        // A tracked file that was renamed to this path.
        if (oldPath is not null
            && !string.Equals(oldPath, path, StringComparison.OrdinalIgnoreCase)
            && _known.TryGetValue(oldPath, out var old)
            && old.Exists)
        {
            _known[oldPath] = old with { Exists = false };
            _known[path] = current;
            return new FileChange(ChangeType.Renamed, path, oldPath, now, fingerprint, _baseline.GetValueOrDefault(oldPath));
        }

        _baseline.TryGetValue(path, out var baselineEntry);

        if (!_known.TryGetValue(path, out var known) || !known.Exists)
        {
            _known[path] = current;

            // Back with exactly its approved content: restored, not new.
            return SameContent(baselineEntry?.Sha256, fingerprint.Sha256)
                ? null
                : new FileChange(ChangeType.Created, path, null, now, fingerprint, baselineEntry);
        }

        _known[path] = current;

        // The file could not be fingerprinted when the baseline was taken (it was locked), so there is nothing to compare with yet.
        if (known.Sha256 is null)
        {
            return null;
        }

        // Same content as last time (a duplicate event), or back to the approved content (reverted): nothing to report.
        if (SameContent(known.Sha256, fingerprint.Sha256) || SameContent(baselineEntry?.Sha256, fingerprint.Sha256))
        {
            return null;
        }

        return new FileChange(ChangeType.Modified, path, null, now, fingerprint, baselineEntry);
    }

    private static bool SameContent(string? first, string? second) =>
        first is not null && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool IsInsideAny(string path, IReadOnlyList<UnreadableDirectory> directories)
    {
        foreach (var directory in directories)
        {
            var prefix = directory.Path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
