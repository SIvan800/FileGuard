namespace FileGuard.Simulator;

/// <summary>
/// The sandbox on disk and the rules that keep the simulator inside it. The simulator overwrites, renames and deletes files, so it works only
/// in a directory that it created itself and marked with a marker file; it will not adopt an existing directory, and it refuses a drive root,
/// the user's profile or any directory above one of the well-known protected directories.
/// The layout is:
///   root\.fileguard-simulator-sandbox   the marker file; without it nothing is done
///   root\testfiles\                     the files of the experiment; this is the directory FileGuard should monitor
///   root\simulator-data\                the simulator's own records (the list of created files and the action log), kept outside
///                                       the test files directory so that FileGuard does not see the simulator's bookkeeping as file activity
/// This class only knows paths and the safety rules for the directory as a whole; the rules for single files are in <see cref="SandboxFiles"/>.
/// </summary>
public sealed class SandboxDirectory
{
    public const string MarkerFileName = ".fileguard-simulator-sandbox";
    public const string TestFilesName = "testfiles";
    public const string DataName = "simulator-data";

    private const string MarkerText =
        "This directory belongs to FileGuard.Simulator.\n" +
        "Files in the 'testfiles' directory are generated for experiments and may be overwritten, renamed and deleted by the simulator.\n" +
        "Do not put your own files here.\n";

    private SandboxDirectory(string root)
    {
        Root = root;
    }

    public string Root { get; }

    public string TestFilesDirectory => Path.Combine(Root, TestFilesName);

    public string DataDirectory => Path.Combine(Root, DataName);

    public string MarkerPath => Path.Combine(Root, MarkerFileName);

    public string CreatedFilesPath => Path.Combine(DataDirectory, "created-files.json");

    public string ActionLogPath => Path.Combine(DataDirectory, "actions.jsonl");

    /// <summary>
    /// Creates a new sandbox. The directory must not exist or must be empty: the simulator never takes over a directory that has content.
    /// </summary>
    public static SandboxDirectory Create(string root)
    {
        var full = FullPathOf(root);
        RejectUnsafe(full);

        if (Directory.Exists(full))
        {
            if (IsReparsePoint(full))
            {
                throw new SandboxException($"{full} is a directory link; the sandbox must be a real directory.");
            }

            if (Directory.EnumerateFileSystemEntries(full).Any())
            {
                throw new SandboxException($"{full} is not empty. The simulator creates its sandbox only in a new or empty directory, so that it never takes over files that are not its own.");
            }
        }

        var sandbox = new SandboxDirectory(full);
        Directory.CreateDirectory(sandbox.TestFilesDirectory);
        Directory.CreateDirectory(sandbox.DataDirectory);
        File.WriteAllText(sandbox.MarkerPath, MarkerText);
        return sandbox;
    }

    /// <summary>
    /// Opens a sandbox that was created earlier. Refused unless the marker file is there with its exact text.
    /// </summary>
    public static SandboxDirectory Open(string root)
    {
        var full = FullPathOf(root);
        RejectUnsafe(full);
        var sandbox = new SandboxDirectory(full);

        if (!File.Exists(sandbox.MarkerPath) || File.ReadAllText(sandbox.MarkerPath) != MarkerText)
        {
            throw new SandboxException($"{full} is not a simulator sandbox (its marker file is missing or was changed). Create one with the 'init' command.");
        }

        foreach (var directory in new[] { full, sandbox.TestFilesDirectory, sandbox.DataDirectory })
        {
            if (!Directory.Exists(directory))
            {
                throw new SandboxException($"The sandbox is damaged: {directory} is missing. Create a new one with the 'init' command.");
            }

            if (IsReparsePoint(directory))
            {
                throw new SandboxException($"{directory} is a directory link; the sandbox must consist of real directories.");
            }
        }

        return sandbox;
    }

    internal static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    internal static bool IsSameOrInside(string path, string parent) =>
        string.Equals(path, parent, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string FullPathOf(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new SandboxException("A directory is required.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    // A sandbox may not be a drive root, a protected directory, or a directory that contains one (a sandbox at C:\Users would contain the profile).
    private static void RejectUnsafe(string full)
    {
        var driveRoot = Path.GetPathRoot(full);
        if (driveRoot is not null && string.Equals(Path.TrimEndingDirectorySeparator(driveRoot), full, StringComparison.OrdinalIgnoreCase))
        {
            throw new SandboxException($"{full} is a drive root; the simulator refuses to work there.");
        }

        var protectedDirectories = new[]
        {
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
        };

        foreach (var location in protectedDirectories)
        {
            var protectedPath = Environment.GetFolderPath(location);
            if (protectedPath.Length == 0)
            {
                continue;
            }

            protectedPath = Path.TrimEndingDirectorySeparator(protectedPath);
            if (IsSameOrInside(protectedPath, full))
            {
                throw new SandboxException($"{full} is, or contains, the protected directory {protectedPath}; the simulator refuses to work there.");
            }
        }
    }
}
