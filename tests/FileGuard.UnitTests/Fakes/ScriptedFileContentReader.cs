using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// A stand-in for the real file reader whose answers are decided by the test, for example "this file is locked twice and then readable",
/// without needing a genuinely locked file. Each file can be given one answer, which is repeated, or a sequence of answers
/// that are used one per read, the last one repeating. A file the test did not script is reported as not found.
/// It also records which files were read, and in what order.
/// </summary>
public sealed class ScriptedFileContentReader : IFileContentReader
{
    private readonly Dictionary<string, Queue<FileReadResult>> _results = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileReadResult> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public List<string> ReadPaths { get; } = [];

    public void Returns(string path, params FileReadResult[] results)
    {
        lock (_gate)
        {
            _results[path] = new Queue<FileReadResult>(results);
            _last.Remove(path);
        }
    }

    public Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ReadPaths.Add(path);

            if (_results.TryGetValue(path, out var queue) && queue.Count > 0)
            {
                _last[path] = queue.Dequeue();
            }

            return Task.FromResult(_last.GetValueOrDefault(path, FileReadResult.Failure(FileReadStatus.NotFound)));
        }
    }
}
