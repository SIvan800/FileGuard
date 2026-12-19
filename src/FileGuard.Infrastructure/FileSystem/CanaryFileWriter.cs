using FileGuard.Core.Interfaces;

namespace FileGuard.Infrastructure.FileSystem;

/// <summary>
/// The component that actually writes a canary file to disk. It is the only code in FileGuard that writes into the user's monitored
/// directories (the permission check only creates and removes its own temporary probes). It does nothing but write: CanaryService decides
/// whether a canary should be written, and looks at what a file contains through the normal file reader.
/// A new canary is created with "create new" semantics, so if a file appeared at that path in the meantime the write fails with an IOException
/// instead of replacing it. The file gets ordinary attributes (not hidden and not read-only), as the design asks, and is flushed to disk
/// before the call returns.
/// </summary>
public sealed class CanaryFileWriter : ICanaryFileWriter
{
    public void Write(string path, ReadOnlyMemory<byte> content, bool overwriteExisting)
    {
        var mode = overwriteExisting ? FileMode.Create : FileMode.CreateNew;

        using var stream = new FileStream(path, mode, FileAccess.Write, FileShare.None);
        stream.Write(content.Span);
        stream.Flush(flushToDisk: true);
    }
}
