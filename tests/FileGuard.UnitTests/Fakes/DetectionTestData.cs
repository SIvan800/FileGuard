using System.Text;
using FileGuard.Core.Detection;
using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// Builders for the detector tests. The content is generated: ordinary readable text (low entropy, like a document),
/// seeded random bytes (high entropy, like encrypted data), and mixtures of the two (a file that is only partly encrypted).
/// Fingerprints are computed by the real ContentFingerprinter, so the entropy values in the tests are the ones FileGuard would measure.
/// Also builds baseline entries and file changes around those fingerprints.
/// </summary>
public static class DetectionTestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private const string Paragraph =
        "The quarterly report shows that revenue grew in every region while costs stayed flat. "
        + "Customers in the north renewed early, and the support team closed most tickets within a day. ";

    /// <summary>
    /// Readable English-like text of exactly the given size: what an ordinary document looks like to an entropy measurement.
    /// </summary>
    public static byte[] TextBytes(int size)
    {
        var text = new StringBuilder();
        while (text.Length < size)
        {
            text.Append(Paragraph);
        }

        return Encoding.ASCII.GetBytes(text.ToString(0, size));
    }

    /// <summary>
    /// Random bytes (the same ones for the same seed): what encrypted data, and a ZIP or JPG, looks like to an entropy measurement.
    /// </summary>
    public static byte[] RandomBytes(int size, int seed = 1)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>
    /// The original content with its first part replaced by random bytes, like ransomware that encrypts only a part of every file.
    /// </summary>
    public static byte[] PartlyEncrypted(byte[] original, double fraction, int seed = 1)
    {
        var result = (byte[])original.Clone();
        var count = (int)(result.Length * fraction);
        new Random(seed).NextBytes(result.AsSpan(0, count));
        return result;
    }

    public static FileFingerprint FingerprintOf(byte[] content) =>
        ContentFingerprinter.ComputeAsync(new MemoryStream(content)).GetAwaiter().GetResult();

    public static BaselineEntry EntryOf(string path, byte[] content) => EntryOf(path, FingerprintOf(content));

    public static BaselineEntry EntryOf(string path, FileFingerprint fingerprint) =>
        new(path, Path.GetExtension(path).ToLowerInvariant(), fingerprint.SizeBytes, TestData.Time1,
            FileReadStatus.Success, fingerprint.Sha256, fingerprint.Entropy);

    public static FileChange Modified(string path, byte[] baselineContent, byte[] currentContent) =>
        new(ChangeType.Modified, path, null, Now, FingerprintOf(currentContent), EntryOf(path, baselineContent));

    /// <summary>
    /// A rename of a file the baseline knew: the baseline entry is the one of the old path, as ChangeTracker builds it.
    /// </summary>
    public static FileChange Renamed(string oldPath, string newPath, byte[] baselineContent, byte[] currentContent) =>
        new(ChangeType.Renamed, newPath, oldPath, Now, FingerprintOf(currentContent), EntryOf(oldPath, baselineContent));

    /// <summary>
    /// A rename of a file the baseline never knew, such as the temporary file that a program renames when it saves.
    /// </summary>
    public static FileChange RenamedUnknownFile(string oldPath, string newPath, byte[] currentContent) =>
        new(ChangeType.Renamed, newPath, oldPath, Now, FingerprintOf(currentContent), null);

    public static FileChange Created(string path, byte[] content, BaselineEntry? baseline = null) =>
        new(ChangeType.Created, path, null, Now, FingerprintOf(content), baseline);

    public static FileChange Deleted(string path, BaselineEntry? baseline = null) =>
        new(ChangeType.Deleted, path, null, Now, null, baseline);
}
