using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// A pretend disk for the canary tests. It is both the reader and the writer that CanaryService uses, so a file that the service writes
/// is the file it reads next, just as on a real disk. It follows the writer's contract (writing a new file fails when the path exists),
/// and lets a test make a path locked, a directory, or impossible to write, and see exactly what was written.
/// </summary>
public sealed class FakeCanaryDisk : IFileContentReader, ICanaryFileWriter
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileReadStatus> _unreadable = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failingWrites = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every write that was made, in order: the path and whether it was allowed to replace an existing file.
    /// </summary>
    public List<(string Path, bool OverwriteExisting)> Writes { get; } = [];

    public void Put(string path, string text) => _files[path] = System.Text.Encoding.UTF8.GetBytes(text);

    public void Put(string path, ReadOnlyMemory<byte> content) => _files[path] = content.ToArray();

    public void Remove(string path) => _files.Remove(path);

    public void MakeDirectory(string path) => _directories.Add(path);

    public void MakeUnreadable(string path, FileReadStatus status) => _unreadable[path] = status;

    public void FailWritesTo(string path) => _failingWrites.Add(path);

    public bool Exists(string path) => _files.ContainsKey(path);

    public byte[] ContentOf(string path) => _files[path];

    public Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (_unreadable.TryGetValue(path, out var status))
        {
            return Task.FromResult(FileReadResult.Failure(status));
        }

        if (_directories.Contains(path))
        {
            return Task.FromResult(FileReadResult.Failure(FileReadStatus.IsDirectory));
        }

        return Task.FromResult(_files.TryGetValue(path, out var content)
            ? FileReadResult.Success(DetectionTestData.FingerprintOf(content))
            : FileReadResult.Failure(FileReadStatus.NotFound));
    }

    public void Write(string path, ReadOnlyMemory<byte> content, bool overwriteExisting)
    {
        Writes.Add((path, overwriteExisting));

        if (_failingWrites.Contains(path))
        {
            throw new IOException("The disk is full.");
        }

        if (!overwriteExisting && _files.ContainsKey(path))
        {
            throw new IOException($"The file '{path}' already exists.");
        }

        _files[path] = content.ToArray();
    }
}
