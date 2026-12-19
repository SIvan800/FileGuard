using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Core.Services;

/// <summary>
/// The use case "take the snapshot". It coordinates the file lister (which files exist?) and the file reader
/// (what is inside each one?) and assembles the results into a Baseline.
/// StartupRunner triggers it, when no baseline exists yet or when the user starts FileGuard with --rebaseline.
/// It contains no disk code of its own, and it does not save the result; keeping the baseline is IBaselineStore's job.
/// A file that cannot be read is recorded together with the reason, so one problem file never blocks the snapshot.
/// The canary files, which are planted just before the snapshot, are ordinary files to it except that their entries are flagged.
/// </summary>
public sealed class CreateBaselineService(
    IFileEnumerator fileEnumerator,
    IFileContentReader contentReader,
    TimeProvider timeProvider) : ICreateBaselineService
{
    /// <summary>
    /// Enumerates the monitored directories, fingerprints every file in them, and returns the resulting baseline.
    /// </summary>
    /// <param name="monitoredDirectories">The directories from appsettings.json. They are also stored in the baseline,
    /// so a later run can tell whether the configuration changed.</param>
    /// <param name="canaryPaths">The canary files that were planted before this snapshot; their entries are flagged as canaries.</param>
    public async Task<Baseline> CreateAsync(
        IReadOnlyList<string> monitoredDirectories,
        IReadOnlyCollection<string> canaryPaths,
        CancellationToken cancellationToken = default)
    {
        var canaries = new HashSet<string>(canaryPaths, StringComparer.OrdinalIgnoreCase);
        var scan = fileEnumerator.Enumerate(monitoredDirectories);
        var entries = new List<BaselineEntry>(scan.Files.Count);

        foreach (var file in scan.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await contentReader.ReadAsync(file.Path, cancellationToken);

            // The file was deleted between the listing and the read, so it is not part of the known state.
            if (result.Status == FileReadStatus.NotFound)
            {
                continue;
            }

            entries.Add(ToEntry(file, result, canaries.Contains(file.Path)));
        }

        return new Baseline(
            timeProvider.GetUtcNow().UtcDateTime,
            [.. monitoredDirectories],
            entries,
            scan.UnreadableDirectories);
    }

    private static BaselineEntry ToEntry(FileMetadata file, FileReadResult result, bool isCanary)
    {
        var suffix = Path.GetExtension(file.Path).ToLowerInvariant(); // .NET calls the suffix "extension"
        var fingerprint = result.Fingerprint;

        return new BaselineEntry(
            file.Path,
            suffix,
            fingerprint?.SizeBytes ?? file.SizeBytes,
            file.LastWriteTimeUtc,
            result.Status,
            fingerprint?.Sha256,
            fingerprint?.Entropy,
            isCanary);
    }
}
