using System.Buffers;
using System.Security.Cryptography;
using FileGuard.Core.Models;

namespace FileGuard.Core.Detection;

/// <summary>
/// Turns the content of a file into its FileGuard fingerprint: the hash, the size and the entropy.
/// The content is read only once and both values are produced together, so fingerprinting a file costs a single pass.
/// It works on any stream of bytes and not on a file path, so it does not care where the data comes from;
/// FileContentReader feeds it real files, and tests feed it data held in memory.
/// </summary>
public static class ContentFingerprinter
{
    private const int BufferSize = 81920;

    /// <summary>
    /// Reads the stream to its end and returns its fingerprint.
    /// </summary>
    public static async Task<FileFingerprint> ComputeAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        // IncrementalHash lets the hash be built chunk by chunk, so a huge file never has to fit in memory.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var byteCounts = new long[256];
        long totalBytes = 0;

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);

                for (var i = 0; i < read; i++)
                {
                    byteCounts[buffer[i]]++;
                }

                totalBytes += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new FileFingerprint(
            Convert.ToHexStringLower(hash.GetHashAndReset()),
            totalBytes,
            EntropyCalculator.Calculate(byteCounts));
    }
}
