namespace FileGuard.Core.Models;

/// <summary>
/// What FileGuard knows about one file at the moment the baseline was taken: its path, extension (lowercase, with the dot),
/// size, last-modified time, hash and entropy. It is the known-good reference that later changes are compared against.
/// For a file that could not be read, ReadStatus says why, and the hash and entropy stay empty.
/// </summary>
public sealed record BaselineEntry(
    string Path,
    string Extension,
    long SizeBytes,
    DateTime LastWriteTimeUtc,
    FileReadStatus ReadStatus,
    string? Sha256,
    double? Entropy);
