namespace FileGuard.Core.Models;

/// <summary>
/// The answer to "what is in this file?": either a fingerprint, or the reason the file could not be read.
/// Problems are returned as a value instead of being thrown, so one unreadable file
/// never stops the work on all the other files.
/// A successful read also carries the file's last-modified time as it was while reading, so ChangeTracker
/// can later tell, from the file list alone, whether the file has changed since.
/// </summary>
public sealed record FileReadResult(FileReadStatus Status, FileFingerprint? Fingerprint = null, DateTime? LastWriteTimeUtc = null)
{
    public static FileReadResult Success(FileFingerprint fingerprint, DateTime? lastWriteTimeUtc = null) =>
        new(FileReadStatus.Success, fingerprint, lastWriteTimeUtc);

    public static FileReadResult Failure(FileReadStatus status) => new(status);
}
