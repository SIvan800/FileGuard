using FileGuard.Core.Services;
using FileGuard.UnitTests.Fakes;

namespace FileGuard.UnitTests.Services;

public class CanaryContentTests
{
    [Fact]
    public void Text_IsLargeEnoughForTheEntropyDetectorToLookAtIt()
    {
        // The entropy detector ignores files under 1 KB, so a canary that is encrypted would not raise an entropy signal if it were smaller.
        Assert.InRange(CanaryContent.Bytes.Length, 1024, 8 * 1024);
    }

    [Fact]
    public void Text_LooksLikeAnOrdinaryDocument_NotLikeRandomData()
    {
        var fingerprint = DetectionTestData.FingerprintOf(CanaryContent.Bytes.ToArray());

        Assert.InRange(fingerprint.Entropy, 3.0, 5.5); // readable English is about 4 bits per byte; encrypted data is about 8
    }

    [Fact]
    public void Text_SaysWhatTheFileIsAndThatItMustBeLeftAlone()
    {
        Assert.StartsWith("This is a FileGuard canary file.", CanaryContent.Text);
        Assert.Contains("Please do not edit, move, rename or delete this file", CanaryContent.Text);
        Assert.Contains("--restore-canaries", CanaryContent.Text);
    }

    [Fact]
    public void Hash_IsTheHashOfTheBytesThatAreWritten()
    {
        var fingerprint = DetectionTestData.FingerprintOf(CanaryContent.Bytes.ToArray());

        Assert.Equal(fingerprint.Sha256, CanaryContent.Sha256);
        Assert.Equal(64, CanaryContent.Sha256.Length);
    }

    [Fact]
    public void Bytes_UseUnixLineEndingsAndNoByteOrderMark_SoTheyAreTheSameOnEveryMachine()
    {
        var bytes = CanaryContent.Bytes.ToArray();

        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Equal(CanaryContent.Text, System.Text.Encoding.UTF8.GetString(bytes));
        Assert.EndsWith("\n", CanaryContent.Text);
    }

    [Fact]
    public void Text_IsPlainAscii()
    {
        Assert.All(CanaryContent.Bytes.ToArray(), b => Assert.True(b < 128));
    }
}
