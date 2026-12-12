namespace FileGuard.Core.Settings;

/// <summary>
/// A toolbox for comparing directory paths: "are these two paths the same directory?", "is this directory inside that one?",
/// "do these two lists contain the same directories?".
/// It is not a validator and nothing triggers it on its own; other components call it whenever they need to compare paths.
/// Comparing raw text would be unreliable on Windows, where C:\Data, c:\data\ and C:\Other\..\Data are all the same directory.
/// It is used by SettingsValidator (overlapping directories, where the baseline directory is allowed to be),
/// by StartupRunner (did the monitored directories change since the baseline was made?)
/// and by BaselineSummary (which monitored directory does a file belong to?).
/// It only works on the text of the paths and never touches the disk.
/// </summary>
public static class DirectoryPaths
{
    /// <summary>
    /// Checks that a piece of text is a usable full path, and returns it in a standard form
    /// so that different spellings of the same directory compare as equal.
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = "";

        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            normalized = Normalize(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// The standard form of a full path: no "." or ".." parts and no trailing backslash.
    /// </summary>
    public static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Answers "are these two paths the same directory?", ignoring letter case and trailing backslashes.
    /// </summary>
    public static bool AreSame(string first, string second) =>
        string.Equals(Normalize(first), Normalize(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Answers "is this path somewhere below that directory?". C:\Data\a is inside C:\Data, but C:\Data2 is not.
    /// </summary>
    public static bool IsInside(string path, string directory)
    {
        var normalizedPath = Normalize(path);
        var normalizedDirectory = Normalize(directory);

        if (normalizedPath.Length <= normalizedDirectory.Length ||
            !normalizedPath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // The directory must end exactly at a separator, otherwise C:\Data2 would count as inside C:\Data.
        return Path.EndsInDirectorySeparator(normalizedDirectory) ||
               normalizedPath[normalizedDirectory.Length] == Path.DirectorySeparatorChar;
    }

    /// <summary>
    /// Answers "do these two lists contain the same directories?", regardless of order, letter case and trailing backslashes.
    /// </summary>
    public static bool SameSet(IEnumerable<string> first, IEnumerable<string> second)
    {
        var firstSet = first.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var secondSet = second.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return firstSet.SetEquals(secondSet);
    }
}
