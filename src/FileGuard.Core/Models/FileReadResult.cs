namespace FileGuard.Core.Models;

/// <summary>
/// The answer to "what is in this file?": either a fingerprint, or the reason the file could not be read.
/// Problems are returned as a value instead of being thrown, so one unreadable file
/// never stops the work on all the other files.
/// </summary>
public sealed record FileReadResult(FileReadStatus Status, FileFingerprint? Fingerprint = null)
{
    public static FileReadResult Success(FileFingerprint fingerprint) => new(FileReadStatus.Success, fingerprint);

    public static FileReadResult Failure(FileReadStatus status) => new(status);
}
