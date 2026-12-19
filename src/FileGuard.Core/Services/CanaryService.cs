using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Services;

/// <summary>
/// The rules for FileGuard's decoy files. It decides where canaries go, whether a canary has to be created, and what to do when something
/// is already there; it does no disk work itself. Looking at a file goes through IFileContentReader (the same reader the rest of FileGuard
/// uses) and writing goes through ICanaryFileWriter.
/// Planting happens only while a baseline is being created (the first run or --rebaseline). Every monitored directory gets one canary per
/// configured name, in its top level. A name that is free gets a new canary; a file with that name that contains exactly the canary text is
/// FileGuard's own from an earlier run and is kept; a file with that name and any other content may belong to the user, so FileGuard never
/// overwrites it: all such conflicts are reported together and nothing is written.
/// Restoring happens only on the user's request (--restore-canaries). It rewrites the canaries that the baseline flags and that are missing
/// or changed, so the analyzer later finds content equal to the baseline and has nothing to report. FileGuard never creates or repairs a
/// canary on its own while it monitors, or at a normal start, because that would hide the very tampering the canaries are there to show.
/// </summary>
public sealed class CanaryService(
    IFileContentReader reader,
    ICanaryFileWriter writer,
    CanarySettings settings) : ICanaryService
{
    public async Task<CanaryPlanting> PlantAsync(IReadOnlyList<string> monitoredDirectories, CancellationToken cancellationToken = default)
    {
        var paths = PathsFor(monitoredDirectories);
        var toCreate = new List<string>();
        var problems = new List<string>();
        var kept = 0;

        // First look at every path, so that a conflict is found before anything is written.
        foreach (var path in paths)
        {
            var result = await reader.ReadAsync(path, cancellationToken);

            switch (result.Status)
            {
                case FileReadStatus.NotFound:
                    toCreate.Add(path);
                    break;

                case FileReadStatus.Success when IsCanaryText(result.Fingerprint):
                    kept++;
                    break;

                case FileReadStatus.Success:
                    problems.Add($"'{path}' already exists and is not a FileGuard canary file. FileGuard never overwrites a file it did not create. "
                        + "Rename or remove that file, or choose other names in Canary:FileNames in appsettings.json.");
                    break;

                case FileReadStatus.IsDirectory:
                    problems.Add($"'{path}' is a directory, so FileGuard cannot place a canary file there. Rename or remove it, or choose other names in Canary:FileNames in appsettings.json.");
                    break;

                default:
                    problems.Add($"FileGuard could not check '{path}' ({Describe(result.Status)}), so it cannot tell whether a canary file can be placed there.");
                    break;
            }
        }

        if (problems.Count > 0)
        {
            return new CanaryPlanting(paths, 0, kept, problems);
        }

        var created = 0;
        foreach (var path in toCreate)
        {
            var problem = TryWrite(path, overwriteExisting: false);
            if (problem is null)
            {
                created++;
            }
            else
            {
                problems.Add(problem);
            }
        }

        return new CanaryPlanting(paths, created, kept, problems);
    }

    public async Task<CanaryRestoration> RestoreAsync(Baseline baseline, CancellationToken cancellationToken = default)
    {
        var restored = new List<string>();
        var problems = new List<string>();
        var intact = 0;

        foreach (var entry in baseline.Entries.Where(e => e.IsCanary))
        {
            // The baseline remembers what this canary contained. If that is not the text this version of FileGuard writes, restoring
            // would produce a file that still differs from the baseline, so say so instead of pretending to fix it.
            if (!string.Equals(entry.Sha256, CanaryContent.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"'{entry.Path}' was recorded with different canary text than this version of FileGuard writes. Run FileGuard with --rebaseline to place the canary files again.");
                continue;
            }

            var result = await reader.ReadAsync(entry.Path, cancellationToken);

            switch (result.Status)
            {
                case FileReadStatus.Success when IsCanaryText(result.Fingerprint):
                    intact++;
                    break;

                case FileReadStatus.NotFound:
                case FileReadStatus.Success:
                    var problem = TryWrite(entry.Path, overwriteExisting: result.Status == FileReadStatus.Success);
                    if (problem is null)
                    {
                        restored.Add(entry.Path);
                    }
                    else
                    {
                        problems.Add(problem);
                    }

                    break;

                case FileReadStatus.IsDirectory:
                    problems.Add($"'{entry.Path}' is now a directory, so the canary file cannot be written again. Rename or remove it.");
                    break;

                default:
                    problems.Add($"FileGuard could not check '{entry.Path}' ({Describe(result.Status)}), so it did not restore it.");
                    break;
            }
        }

        return new CanaryRestoration(restored, intact, problems);
    }

    /// <summary>
    /// The full path of every canary: each configured name in the top level of each monitored directory.
    /// </summary>
    private List<string> PathsFor(IReadOnlyList<string> monitoredDirectories)
    {
        var paths = new List<string>();
        foreach (var directory in monitoredDirectories)
        {
            foreach (var name in settings.EffectiveFileNames)
            {
                paths.Add(Path.GetFullPath(Path.Combine(directory, name)));
            }
        }

        return paths;
    }

    private static bool IsCanaryText(FileFingerprint? fingerprint) =>
        fingerprint is not null && string.Equals(fingerprint.Sha256, CanaryContent.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Writes a canary and returns null, or returns a message when the disk refused.
    /// </summary>
    private string? TryWrite(string path, bool overwriteExisting)
    {
        try
        {
            writer.Write(path, CanaryContent.Bytes, overwriteExisting);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var reason = ex is UnauthorizedAccessException ? "access denied" : ex.Message.TrimEnd('.');
            return $"FileGuard could not write the canary file '{path}': {reason}.";
        }
    }

    private static string Describe(FileReadStatus status) => status switch
    {
        FileReadStatus.Locked or FileReadStatus.Unstable => "it is in use by another program",
        FileReadStatus.AccessDenied => "access denied",
        _ => "it could not be read",
    };
}
