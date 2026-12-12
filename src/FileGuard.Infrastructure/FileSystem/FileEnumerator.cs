using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.FileSystem;

/// <summary>
/// The inventory taker. It walks through the monitored directories and all their subdirectories and writes down every file,
/// with its size and last-modified time, without opening any file. CreateBaselineService uses this list
/// to know which files exist and therefore need to be fingerprinted.
/// It includes hidden and system files, does not follow directory links (so a link pointing back up the tree can never cause a loop),
/// and reports the directories it is not allowed to open instead of failing, so the rest of the scan still completes.
/// </summary>
public sealed class FileEnumerator : IFileEnumerator
{
    // By default .NET skips hidden and system files. Passing no attributes to skip includes them.
    private static readonly EnumerationOptions ListingOptions = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>
    /// Lists all the files below the given directories, sorted by path so the result is always in the same order.
    /// </summary>
    public FileScanResult Enumerate(IReadOnlyList<string> directories)
    {
        var files = new List<FileMetadata>();
        var unreadable = new List<UnreadableDirectory>();

        foreach (var directory in directories)
        {
            ScanDirectory(directory, files, unreadable);
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        unreadable.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return new FileScanResult(files, unreadable);
    }

    /// <summary>
    /// Lists one monitored directory and everything below it. A directory that cannot be opened is noted as unreadable
    /// and the walk continues with the other directories.
    /// </summary>
    private static void ScanDirectory(string root, List<FileMetadata> files, List<UnreadableDirectory> unreadable)
    {
        // A stack instead of recursion, so a very deep directory tree cannot overflow the call stack.
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            try
            {
                foreach (var entry in directory.EnumerateFileSystemInfos("*", ListingOptions))
                {
                    if (entry is DirectoryInfo subdirectory)
                    {
                        if (!subdirectory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            pending.Push(subdirectory);
                        }
                    }
                    else if (entry is FileInfo file)
                    {
                        files.Add(new FileMetadata(file.FullName, file.Length, file.LastWriteTimeUtc));
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                unreadable.Add(new UnreadableDirectory(directory.FullName, "Access denied"));
            }
            catch (IOException ex)
            {
                unreadable.Add(new UnreadableDirectory(directory.FullName, ex.Message));
            }
        }
    }
}
