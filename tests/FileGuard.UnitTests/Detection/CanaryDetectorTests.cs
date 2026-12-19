using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.UnitTests.Fakes;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Detection;

/// <summary>
/// The canary detector: any change to a file that the baseline flags as a canary is reported, and nothing else is.
/// </summary>
public class CanaryDetectorTests
{
    private const string CanaryPath = @"C:\Docs\Important-Notes.txt";

    private readonly CanaryDetector _detector = new();

    private static byte[] CanaryBytes => CanaryContent.Bytes.ToArray();

    private static BaselineEntry CanaryEntry(string path = CanaryPath) => EntryOf(path, CanaryBytes) with { IsCanary = true };

    [Fact]
    public void ModifiedCanary_IsReported()
    {
        var change = Modified(CanaryPath, CanaryBytes, RandomBytes(3000)) with { Baseline = CanaryEntry() };

        var signal = Assert.IsType<CanarySignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(CanaryPath, signal.Path);
        Assert.Equal(ChangeType.Modified, signal.Type);
        Assert.Null(signal.OldPath);
        Assert.Equal(Now, signal.DetectedAt);
    }

    [Fact]
    public void DeletedCanary_IsReported()
    {
        var signal = Assert.IsType<CanarySignal>(Assert.Single(_detector.Inspect(Deleted(CanaryPath, CanaryEntry()))));

        Assert.Equal(ChangeType.Deleted, signal.Type);
    }

    [Fact]
    public void RenamedCanary_IsReported_WithItsOldAndNewPath()
    {
        var change = Renamed(CanaryPath, CanaryPath + ".locked", CanaryBytes, RandomBytes(3000)) with { Baseline = CanaryEntry() };

        var signal = Assert.IsType<CanarySignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(ChangeType.Renamed, signal.Type);
        Assert.Equal(CanaryPath + ".locked", signal.Path);
        Assert.Equal(CanaryPath, signal.OldPath);
    }

    [Fact]
    public void CanaryPathFilledAgainWithOtherContent_IsReported()
    {
        var change = Created(CanaryPath, TextBytes(2000), CanaryEntry());

        var signal = Assert.IsType<CanarySignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(ChangeType.Created, signal.Type);
    }

    [Fact]
    public void ChangeToAnOrdinaryFile_IsNotReported()
    {
        var path = @"C:\Docs\report.docx";

        Assert.Empty(_detector.Inspect(Modified(path, TextBytes(2000), RandomBytes(2000))));
        Assert.Empty(_detector.Inspect(Deleted(path, EntryOf(path, TextBytes(2000)))));
    }

    [Fact]
    public void FileWithACanaryNameThatTheBaselineNeverKnew_IsNotReported()
    {
        // For example a user's own file in a subdirectory: only entries that FileGuard flagged when it planted them count.
        Assert.Empty(_detector.Inspect(Created(@"C:\Docs\sub\Important-Notes.txt", TextBytes(2000))));
    }

    [Fact]
    public void BaselineEntryWithTheCanaryNameButNoFlag_IsNotReported()
    {
        var change = Modified(CanaryPath, CanaryBytes, RandomBytes(3000));

        Assert.False(change.Baseline!.IsCanary);
        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void Inspect_IsPure_TheSameChangeGivesTheSameAnswer()
    {
        var change = Deleted(CanaryPath, CanaryEntry());

        Assert.Equal(_detector.Inspect(change), _detector.Inspect(change));
    }

    [Fact]
    public void EncryptedAndRenamedCanary_AlsoRaisesTheEntropyAndSuffixSignals_EachDetectorOnItsOwn()
    {
        var change = Renamed(CanaryPath, CanaryPath + ".locked", CanaryBytes, RandomBytes(CanaryBytes.Length)) with { Baseline = CanaryEntry() };
        var settings = new FileGuard.Core.Settings.DetectionSettings { SuspiciousSuffixes = [".locked"] };

        var signals = new FileGuard.Core.Interfaces.IFileChangeDetector[]
            { _detector, new EntropyIncreaseDetector(settings), new SuffixDetector(settings) }
            .SelectMany(d => d.Inspect(change))
            .ToList();

        Assert.Single(signals.OfType<CanarySignal>());
        Assert.Single(signals.OfType<EntropyIncreaseSignal>());
        Assert.Single(signals.OfType<SuspiciousSuffixSignal>());
    }
}
