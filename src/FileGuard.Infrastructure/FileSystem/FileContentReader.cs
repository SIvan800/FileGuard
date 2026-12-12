using FileGuard.Core.Detection;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.FileSystem;

/// <summary>
/// The component that actually opens files. It reads a file from disk, hands the content to ContentFingerprinter,
/// and returns the fingerprint. It opens files in a way that lets other programs keep using them,
/// so FileGuard never causes a "file in use" error for the user.
/// Every reading problem (missing, locked, access denied) is turned into a FileReadStatus instead of an exception.
/// </summary>
public sealed class FileContentReader : IFileContentReader
{
    // Windows error codes for "another program has the file open" and "part of the file is locked".
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;

    /// <summary>
    /// Reads the file and returns either its fingerprint or the reason it could not be read.
    /// </summary>
    public async Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = 0, // the fingerprinter has its own buffer
            });

            var fingerprint = await ContentFingerprinter.ComputeAsync(stream, cancellationToken);   //calculate hash + entropy
            return FileReadResult.Success(fingerprint);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileReadResult.Failure(FileReadStatus.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            return FileReadResult.Failure(FileReadStatus.AccessDenied);
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation)
        {
            return FileReadResult.Failure(FileReadStatus.Locked);
        }
        catch (IOException)
        {
            return FileReadResult.Failure(FileReadStatus.Failed);
        }
    }
}
