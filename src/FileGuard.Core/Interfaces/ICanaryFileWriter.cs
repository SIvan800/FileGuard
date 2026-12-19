namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for "write a canary file". It is the only place where FileGuard writes into the user's monitored directories,
/// which is why it is a contract: tests replace it with an in-memory fake instead of writing into real directories.
/// It only writes. Whether a canary should be created, kept or restored is decided by CanaryService, and what a file currently contains
/// is found out through IFileContentReader.
/// </summary>
public interface ICanaryFileWriter
{
    /// <summary>
    /// Writes the content to the path. With overwriteExisting false it fails with an IOException if the file already exists, so a file
    /// that FileGuard did not create can never be replaced by mistake; with true it replaces the file (used to restore a changed canary).
    /// </summary>
    void Write(string path, ReadOnlyMemory<byte> content, bool overwriteExisting);
}
