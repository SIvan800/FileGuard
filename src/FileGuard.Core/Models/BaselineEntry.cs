namespace FileGuard.Core.Models;

/// <summary>
/// What FileGuard knows about one file at the moment the baseline was taken: its path, suffix (lowercase, with the dot, for example ".docx"),
/// size, last-modified time, hash and entropy. It is the known-good reference that later changes are compared against.
/// For a file that could not be read, ReadStatus says why, and the hash and entropy stay empty.
/// IsCanary marks the decoy files that FileGuard itself planted. They are ordinary entries in every other respect, so the same machinery
/// that notices any change also notices a change to a canary, and CanaryDetector only has to look at this flag.
/// </summary>
public sealed record BaselineEntry(
    string Path,
    string Suffix,
    long SizeBytes,
    DateTime LastWriteTimeUtc,
    FileReadStatus ReadStatus,
    string? Sha256,
    double? Entropy,
    bool IsCanary = false);
