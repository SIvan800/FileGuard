using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// A stand-in for the real file lister. It returns whatever list of files the test gives it, so the baseline logic
/// can be tested without any real directories. It also remembers which directories it was asked to scan.
/// </summary>
public sealed class InMemoryFileEnumerator : IFileEnumerator
{
    public FileScanResult Result { get; set; } = new([], []);

    public IReadOnlyList<string>? ScannedDirectories { get; private set; }

    public FileScanResult Enumerate(IReadOnlyList<string> directories)
    {
        ScannedDirectories = directories;
        return Result;
    }
}
