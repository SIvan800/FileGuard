using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for "give me an inventory of the files in these directories".
/// Core states what it needs; Infrastructure fulfils it with the real disk (FileEnumerator),
/// and tests fulfil it with an in-memory list. This keeps the baseline logic independent of the file system.
/// </summary>
public interface IFileEnumerator
{
    FileScanResult Enumerate(IReadOnlyList<string> directories);
}
