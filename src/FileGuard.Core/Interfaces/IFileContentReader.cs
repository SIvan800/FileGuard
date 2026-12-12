using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for "tell me what is inside this file".
/// Core states what it needs; Infrastructure does the real reading (FileContentReader),
/// and tests substitute scripted answers such as "this file is locked", without needing a genuinely locked file.
/// </summary>
public interface IFileContentReader
{
    Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default);
}
