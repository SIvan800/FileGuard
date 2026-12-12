namespace FileGuard.Core.Models;

/// <summary>
/// Everything the directory scan found: the files, plus the directories it was not allowed to look into.
/// It is the hand-over from the file lister to the baseline builder.
/// </summary>
public sealed record FileScanResult(
    IReadOnlyList<FileMetadata> Files,
    IReadOnlyList<UnreadableDirectory> UnreadableDirectories);
