using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileGuard.Simulator;

/// <summary>
/// The only way the simulator touches files. It keeps the list of the files the simulator created (the manifest, saved as
/// created-files.json, with the type of each file) and enforces the rules for every single operation:
///  - the path must be inside the test files directory, after resolving ".." and the like;
///  - no directory on the way, and not the file itself, may be a directory link (junction or symbolic link), because a link could lead out of the sandbox;
///  - an existing file may be read, overwritten, renamed or deleted only if it is on the list. A file that is not on the list, for example
///    one the user put there or FileGuard's own canary files, is left alone, with one exception: <see cref="Borrow"/> lets a scenario
///    that was asked to attack the canary files touch exactly those files.
/// A file keeps its type when it is renamed, so a ".docx.locked" is still known to be an office file.
/// Every operation is also written to the action log, so what the simulator did is on record.
/// The list is kept in memory and written by <see cref="Save"/>, which the sandbox calls when a scenario ends, so a killed process can leave
/// the saved list a little behind; a file that is missing from the list is then simply left alone by the next reset.
/// </summary>
public sealed class SandboxFiles
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SandboxDirectory _directory;
    private readonly ActionLog _log;
    private readonly Dictionary<string, TestFileType> _listed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _borrowed = new(StringComparer.OrdinalIgnoreCase);

    public SandboxFiles(SandboxDirectory directory, ActionLog log)
    {
        _directory = directory;
        _log = log;
        Load();
    }

    /// <summary>
    /// The name of the scenario that is running, written into each action of the log.
    /// </summary>
    public string CurrentScenario { get; set; } = "setup";

    /// <summary>
    /// The seed and the number of files the test files were generated with, so that a reset can generate the same ones again.
    /// </summary>
    public int Seed { get; set; } = 1;

    public int FileCount { get; set; }

    public string TestFilesDirectory => _directory.TestFilesDirectory;

    /// <summary>
    /// The files on the list that exist, in a fixed order (by path), so that a scenario always attacks the files in the same order.
    /// </summary>
    public IReadOnlyList<string> ListedPaths =>
        [.. _listed.Keys.Where(File.Exists).OrderBy(path => path, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The files on the list that exist and are of one of the given types, in the same fixed order.
    /// </summary>
    public IReadOnlyList<string> ListedPathsOf(TestFileType types) =>
        [.. ListedPaths.Where(path => types.Includes(_listed[path]))];

    /// <summary>
    /// The type of a file on the list. A borrowed file (a canary file) is text.
    /// </summary>
    public TestFileType TypeOf(string path)
    {
        var full = Resolve(path);
        return _listed.TryGetValue(full, out var type) ? type : TestFileType.Text;
    }

    /// <summary>
    /// The files that were borrowed (see <see cref="Borrow"/>) and still exist under the name they were borrowed with.
    /// </summary>
    public IReadOnlyList<string> BorrowedPaths =>
        [.. _borrowed.Where(File.Exists).OrderBy(path => path, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Creates a new file, and its directories, and puts it on the list with its type. It never replaces an existing file.
    /// </summary>
    public void Create(string path, byte[] content, TestFileType type = TestFileType.Text)
    {
        var full = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        RequireNoLinks(full);

        using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
        }

        _listed[full] = type;
        Record("Created", full, null);
    }

    public byte[] ReadAll(string path)
    {
        var full = RequireOwned(path);
        return File.ReadAllBytes(full);
    }

    public void Overwrite(string path, byte[] content)
    {
        var full = RequireOwned(path);
        File.WriteAllBytes(full, content);
        Record("Overwritten", full, null, TypeOf(full));
    }

    /// <summary>
    /// Renames (moves) a file. The new name must not exist, unless <paramref name="replaceExisting"/> is set and the file under that name is
    /// also on the list: that is how a program that saves a document by writing a temporary file and renaming it over the original does it.
    /// </summary>
    public void Rename(string path, string newPath, bool replaceExisting = false)
    {
        var full = RequireOwned(path);
        var target = Resolve(newPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        RequireNoLinks(target);

        if (File.Exists(target))
        {
            if (!replaceExisting || !_listed.ContainsKey(target))
            {
                throw new SandboxException($"{target} already exists and is not a file of the simulator that may be replaced.");
            }
        }

        File.Move(full, target, overwrite: replaceExisting);

        var type = TypeOf(full);

        if (_borrowed.Remove(full))
        {
            _borrowed.Add(target);
        }
        else
        {
            _listed.Remove(full);
            _listed[target] = type;
        }

        Record("Renamed", full, target, type);
    }

    public void Delete(string path)
    {
        var full = RequireOwned(path);
        var type = TypeOf(full);
        File.Delete(full);
        _listed.Remove(full);
        _borrowed.Remove(full);
        Record("Deleted", full, null, type);
    }

    /// <summary>
    /// Allows the simulator to touch an existing file that it did not create, for one run. It is used only for FileGuard's canary files,
    /// when the user asked a scenario to attack them. The file must be in the test files directory.
    /// </summary>
    public void Borrow(string path)
    {
        var full = Resolve(path);
        RequireNoLinks(full);

        if (File.Exists(full) && !_listed.ContainsKey(full))
        {
            _borrowed.Add(full);
        }
    }

    /// <summary>
    /// Deletes every file on the list and removes the directories that are left empty (never the test files directory itself).
    /// Files that are not on the list are not touched; the number of those is returned so the user can be told.
    /// </summary>
    public int DeleteAllListed()
    {
        foreach (var path in _listed.Keys.ToArray())
        {
            if (File.Exists(path))
            {
                RequireNoLinks(path);
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        _listed.Clear();
        _borrowed.Clear();
        RemoveEmptyDirectories(TestFilesDirectory);

        return Directory.EnumerateFiles(TestFilesDirectory, "*", SearchOption.AllDirectories).Count();
    }

    public void Save()
    {
        var data = new CreatedFilesDto(
            Seed,
            FileCount,
            [.. _listed
                .Select(file => new CreatedFileDto(Path.GetRelativePath(TestFilesDirectory, file.Key), file.Value))
                .OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)]);

        File.WriteAllText(_directory.CreatedFilesPath, JsonSerializer.Serialize(data, Options));
    }

    private void Load()
    {
        if (!File.Exists(_directory.CreatedFilesPath))
        {
            return;
        }

        var data = JsonSerializer.Deserialize<CreatedFilesDto>(File.ReadAllText(_directory.CreatedFilesPath), Options)
            ?? throw new SandboxException($"{_directory.CreatedFilesPath} could not be read.");

        Seed = data.Seed;
        FileCount = data.FileCount;

        foreach (var file in data.Files)
        {
            _listed[Resolve(Path.Combine(TestFilesDirectory, file.Path))] = file.Type;
        }
    }

    private void Record(string action, string path, string? newPath, TestFileType? type = null) =>
        _log.Append(new SimulatedAction(DateTimeOffset.UtcNow, CurrentScenario, action, path, newPath, type ?? TypeOf(path)));

    // The full path, which must lie inside the test files directory.
    private string Resolve(string path)
    {
        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(TestFilesDirectory, path));

        if (!SandboxDirectory.IsSameOrInside(full, TestFilesDirectory) || string.Equals(full, TestFilesDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new SandboxException($"{full} is outside the sandbox's test files directory ({TestFilesDirectory}); refused.");
        }

        return full;
    }

    // The full path of an existing file that the simulator may touch: it must be on the list (or borrowed) and no link may be on the way.
    private string RequireOwned(string path)
    {
        var full = Resolve(path);

        if (!_listed.ContainsKey(full) && !_borrowed.Contains(full))
        {
            throw new SandboxException($"{full} is not a file that the simulator created; refused.");
        }

        RequireNoLinks(full);
        return full;
    }

    private void RequireNoLinks(string full)
    {
        for (var directory = Path.GetDirectoryName(full); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (Directory.Exists(directory) && SandboxDirectory.IsReparsePoint(directory))
            {
                throw new SandboxException($"{directory} is a directory link, and a link could lead out of the sandbox; refused.");
            }

            if (string.Equals(directory, TestFilesDirectory, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        if (File.Exists(full) && SandboxDirectory.IsReparsePoint(full))
        {
            throw new SandboxException($"{full} is a link, and a link could lead out of the sandbox; refused.");
        }
    }

    private static void RemoveEmptyDirectories(string root)
    {
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            if (SandboxDirectory.IsReparsePoint(directory))
            {
                continue;
            }

            RemoveEmptyDirectories(directory);

            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
    }

    private sealed record CreatedFileDto(string Path, TestFileType Type);

    private sealed record CreatedFilesDto(int Seed, int FileCount, List<CreatedFileDto> Files);
}
