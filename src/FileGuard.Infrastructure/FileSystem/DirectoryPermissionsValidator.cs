using FileGuard.Core.Interfaces;
using FileGuard.Core.Settings;

namespace FileGuard.Infrastructure.FileSystem;

/// <summary>
/// The startup check that FileGuard has the directory permissions it needs. StartupRunner runs it right after the settings
/// are validated and before anything is scanned, so a permission problem is reported up front instead of halfway through.
/// In every monitored directory it proves that FileGuard can list the contents and create and delete files and subdirectories;
/// in the baseline directory it proves that a file can be written (creating the directory if it does not exist yet).
/// It performs the operations for real, which is more reliable than reading permission settings,
/// and it reports the problems of all directories together.
/// </summary>
public sealed class DirectoryPermissionsValidator : IDirectoryPermissionsValidator
{
    private const string ProbePrefix = ".fileguard-probe-";

    /// <summary>
    /// Checks every monitored directory and the baseline directory, and returns one message per problem found.
    /// An empty list means all the directories can be used.
    /// </summary>
    public IReadOnlyList<string> Validate(FileGuardSettings settings)
    {
        var errors = new List<string>();

        foreach (var directory in settings.MonitoredDirectories)
        {
            CheckMonitoredDirectory(directory, errors);
        }

        CheckBaselineDirectory(settings.BaselineDirectory, errors);
        return errors;
    }

    /// <summary>
    /// A monitored directory must exist, be listable, and allow creating and deleting both a file and a subdirectory.
    /// FileGuard needs the write access later to place its own files there.
    /// </summary>
    private static void CheckMonitoredDirectory(string directory, List<string> errors)
    {
        if (!Directory.Exists(directory))
        {
            errors.Add($"'{directory}' does not exist or is not a directory.");
            return;
        }

        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(directory).GetEnumerator();
            entries.MoveNext();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            errors.Add($"'{directory}' cannot be read: {Describe(ex)}.");
            return;
        }

        const string advice = "FileGuard needs write access to its monitored directories. Check the directory's permissions, or Windows 'Controlled directory access'.";

        var fileProblem = TryCreateAndDeleteFile(directory);
        if (fileProblem is not null)
        {
            errors.Add($"In '{directory}' FileGuard cannot create and delete a test file ({fileProblem}). {advice}");
        }

        var directoryProblem = TryCreateAndDeleteDirectory(directory);
        if (directoryProblem is not null)
        {
            errors.Add($"In '{directory}' FileGuard cannot create and delete a test directory ({directoryProblem}). {advice}");
        }
    }

    /// <summary>
    /// The baseline directory is FileGuard's own directory, so it is created when missing. It must then allow writing a file,
    /// because that is where baseline.json is saved.
    /// </summary>
    private static void CheckBaselineDirectory(string baselineDirectory, List<string> errors)
    {
        try
        {
            Directory.CreateDirectory(baselineDirectory);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            errors.Add($"The baseline directory '{baselineDirectory}' cannot be created: {Describe(ex)}.");
            return;
        }

        var problem = TryCreateAndDeleteFile(baselineDirectory);
        if (problem is not null)
        {
            errors.Add($"The baseline directory '{baselineDirectory}' is not writable ({problem}). FileGuard saves baseline.json there.");
        }
    }

    /// <summary>
    /// Creates and removes a temporary file. Returns null when it worked, otherwise a short reason.
    /// </summary>
    private static string? TryCreateAndDeleteFile(string directory)
    {
        var path = Path.Combine(directory, ProbePrefix + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            // DeleteOnClose needs the delete permission, so this proves both create and delete work,
            // and Windows removes the file even if the process is killed in the middle.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return Describe(ex);
        }
    }

    /// <summary>
    /// Creates and removes a temporary subdirectory. Returns null when it worked, otherwise a short reason.
    /// </summary>
    private static string? TryCreateAndDeleteDirectory(string directory)
    {
        var path = Path.Combine(directory, ProbePrefix + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(path);
            Directory.Delete(path);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // If creating worked but deleting did not, do not leave the probe behind.
            TryRemove(path);
            return Describe(ex);
        }
    }

    private static void TryRemove(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Nothing more we can do; the problem has already been reported.
        }
    }

    private static string Describe(Exception ex) =>
        ex is UnauthorizedAccessException ? "access denied" : ex.Message.TrimEnd('.');
}
