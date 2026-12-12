namespace FileGuard.Core.Models;

/// <summary>
/// How an attempt to read a file ended.
/// Reading problems are normal on a live system (a file is open in another program, access is refused),
/// so they are expressed as an ordinary value that the rest of the program can react to.
/// </summary>
public enum FileReadStatus
{
    /// <summary>
    /// The file was read completely.
    /// </summary>
    Success,

    /// <summary>
    /// The file no longer exists.
    /// </summary>
    NotFound,

    /// <summary>
    /// Another program has the file open in a way that prevents reading it.
    /// </summary>
    Locked,

    /// <summary>
    /// Windows does not allow FileGuard to read the file.
    /// </summary>
    AccessDenied,

    /// <summary>
    /// Some other read error.
    /// </summary>
    Failed,

    /// <summary>
    /// The file changed while it was being read, so the fingerprint would describe a mixture of two versions
    /// and cannot be trusted. Reading it again a little later normally succeeds.
    /// </summary>
    Unstable,

    /// <summary>
    /// The path is a directory, not a file. File system events do not say which of the two a path is,
    /// so the reader reports it and the caller decides what a directory event means.
    /// </summary>
    IsDirectory,
}
