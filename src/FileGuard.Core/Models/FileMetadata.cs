namespace FileGuard.Core.Models;

/// <summary>
/// The cheap description of a file: where it is, how big it is and when it was last modified.
/// It comes straight from the directory listing, so it is available without opening the file.
/// It tells the baseline builder which files exist; the content is examined afterwards.
/// </summary>
public sealed record FileMetadata(string Path, long SizeBytes, DateTime LastWriteTimeUtc);
