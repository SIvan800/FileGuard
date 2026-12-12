using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// A stand-in for the real file reader whose answer for each file is decided by the test, for example
/// "this file is locked", without needing a genuinely locked file. A file the test did not script is reported as not found.
/// It also records which files were read, and in what order.
/// </summary>
public sealed class ScriptedFileContentReader : IFileContentReader
{
    private readonly Dictionary<string, FileReadResult> _results = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ReadPaths { get; } = [];

    public void Returns(string path, FileReadResult result) => _results[path] = result;

    public Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ReadPaths.Add(path);
        return Task.FromResult(_results.GetValueOrDefault(path, FileReadResult.Failure(FileReadStatus.NotFound)));
    }
}
