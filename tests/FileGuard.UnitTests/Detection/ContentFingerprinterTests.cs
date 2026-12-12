using System.Security.Cryptography;
using System.Text;
using FileGuard.Core.Detection;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Detection;

public class ContentFingerprinterTests
{
    private static Task<FileFingerprint> FingerprintAsync(byte[] content) =>
        ContentFingerprinter.ComputeAsync(new MemoryStream(content));

    [Fact]
    public async Task Hash_OfAbc_MatchesTheKnownSha256Vector()
    {
        var fingerprint = await FingerprintAsync(Encoding.ASCII.GetBytes("abc"));

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", fingerprint.Sha256);
        Assert.Equal(3, fingerprint.SizeBytes);
    }

    [Fact]
    public async Task EmptyContent_HasTheKnownEmptyHash_AndZeroEntropy()
    {
        var fingerprint = await FingerprintAsync([]);

        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", fingerprint.Sha256);
        Assert.Equal(0, fingerprint.SizeBytes);
        Assert.Equal(0, fingerprint.Entropy);
    }

    [Fact]
    public async Task AllZeroBytes_HaveZeroEntropy()
    {
        var fingerprint = await FingerprintAsync(new byte[10_000]);

        Assert.Equal(0, fingerprint.Entropy);
        Assert.Equal(10_000, fingerprint.SizeBytes);
    }

    [Fact]
    public async Task EveryByteValueEquallyOften_HasEightBitsOfEntropy()
    {
        var content = new byte[256 * 40];
        for (var i = 0; i < content.Length; i++)
        {
            content[i] = (byte)i;
        }

        var fingerprint = await FingerprintAsync(content);

        Assert.Equal(8.0, fingerprint.Entropy, precision: 10);
    }

    [Fact]
    public async Task PlainEnglishText_HasLowEntropy()
    {
        var text = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 200));

        var fingerprint = await FingerprintAsync(Encoding.ASCII.GetBytes(text));

        Assert.InRange(fingerprint.Entropy, 3.0, 5.0);
    }

    [Fact]
    public async Task ContentLargerThanTheReadBuffer_IsHashedCorrectly()
    {
        var content = new byte[300_000]; // several times the 80 KB buffer
        new Random(12345).NextBytes(content);

        var fingerprint = await FingerprintAsync(content);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), fingerprint.Sha256);
        Assert.Equal(300_000, fingerprint.SizeBytes);
        Assert.InRange(fingerprint.Entropy, 7.99, 8.0);
    }

    [Fact]
    public async Task ASlowStreamThatReturnsOneByteAtATime_GivesTheSameResult()
    {
        var content = Encoding.ASCII.GetBytes("abc");

        var fingerprint = await ContentFingerprinter.ComputeAsync(new OneByteAtATimeStream(content));

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", fingerprint.Sha256);
    }

    [Fact]
    public async Task CancelledToken_StopsTheRead()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ContentFingerprinter.ComputeAsync(new MemoryStream(new byte[1000]), cancellation.Token));
    }

    /// <summary>A stream that hands out a single byte per read, like a slow network share might.</summary>
    private sealed class OneByteAtATimeStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
