using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Detection;

/// <summary>
/// The entropy increase detector against generated files: documents that are overwritten with random bytes, edited a little,
/// partly encrypted, and files whose entropy cannot meaningfully rise. The values here use the shipped placeholders (+2.0, 1 KB),
/// so these tests also show what those placeholders do and do not catch.
/// </summary>
public class EntropyIncreaseDetectorTests
{
    private const string Doc = @"C:\Docs\report.docx";
    private const int Size = 20_000;

    private readonly EntropyIncreaseDetector _detector = new(new DetectionSettings());

    [Fact]
    public void DocumentOverwrittenWithRandomBytes_IsReported()
    {
        var change = Modified(Doc, TextBytes(Size), RandomBytes(Size));

        var signal = Assert.IsType<EntropyIncreaseSignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(Doc, signal.Path);
        Assert.Equal(Now, signal.DetectedAt);
        Assert.Equal(change.Baseline!.Entropy, signal.BaselineEntropy);
        Assert.Equal(change.Current!.Entropy, signal.CurrentEntropy);
        Assert.True(signal.Increase > 3, $"text is about 4 bits per byte and random data about 8, but the rise was {signal.Increase:F2}");
    }

    [Fact]
    public void SmallEditToADocument_IsNotReported()
    {
        var original = TextBytes(Size);
        var edited = TextBytes(Size + 400); // a few more sentences at the end

        Assert.Empty(_detector.Inspect(Modified(Doc, original, edited)));
    }

    [Fact]
    public void DocumentWithAFewBytesOverwritten_IsNotReported()
    {
        var original = TextBytes(Size);

        Assert.Empty(_detector.Inspect(Modified(Doc, original, PartlyEncrypted(original, 0.01))));
    }

    [Fact]
    public void FullyAndMostlyEncryptedDocuments_AreReported_ButALightlyEncryptedOneIsNot()
    {
        var original = TextBytes(Size);

        Assert.Single(_detector.Inspect(Modified(Doc, original, PartlyEncrypted(original, 1.0))));
        Assert.Single(_detector.Inspect(Modified(Doc, original, PartlyEncrypted(original, 0.8))));

        // A known limit of the entropy signal: when only a small part of each file is encrypted, the entropy rises too little.
        var lightly = Modified(Doc, original, PartlyEncrypted(original, 0.1));
        Assert.True(lightly.Current!.Entropy > lightly.Baseline!.Entropy, "the entropy did rise a little");
        Assert.Empty(_detector.Inspect(lightly));
    }

    [Fact]
    public void FileThatWasAlreadyRandomLooking_CannotBeReported()
    {
        // A ZIP or a JPG is near 8 bits per byte already. Encrypting it again cannot raise the entropy by 2, so this detector is blind to it.
        var archive = RandomBytes(Size, seed: 1);
        var encryptedArchive = RandomBytes(Size, seed: 2);

        Assert.Empty(_detector.Inspect(Modified(@"C:\Docs\photos.zip", archive, encryptedArchive)));
    }

    [Fact]
    public void FileTooSmallNow_IsIgnored()
    {
        var change = Modified(Doc, TextBytes(Size), RandomBytes(512));

        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void FileThatWasTooSmallInTheBaseline_IsIgnored()
    {
        var change = Modified(Doc, TextBytes(200), RandomBytes(Size));

        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void FileExactlyAsLargeAsTheMinimum_IsInspected()
    {
        var change = Modified(Doc, TextBytes(1024), RandomBytes(1024));

        Assert.Single(_detector.Inspect(change));
    }

    [Fact]
    public void RenamedAndEncryptedFile_IsComparedWithTheBaselineOfItsOldPath()
    {
        var change = Renamed(Doc, Doc + ".locked", TextBytes(Size), RandomBytes(Size));

        var signal = Assert.Single(_detector.Inspect(change));

        Assert.Equal(Doc + ".locked", signal.Path);
        Assert.Equal(change.Baseline!.Entropy, ((EntropyIncreaseSignal)signal).BaselineEntropy);
    }

    [Fact]
    public void Signal_CarriesTheOldPathOfARename_AndNoneOtherwise()
    {
        var renamed = Assert.Single(_detector.Inspect(Renamed(Doc, Doc + ".locked", TextBytes(Size), RandomBytes(Size))));
        var modified = Assert.Single(_detector.Inspect(Modified(Doc, TextBytes(Size), RandomBytes(Size))));

        Assert.Equal(Doc, renamed.OldPath);
        Assert.Equal(Doc + ".locked", renamed.Path);
        Assert.Null(modified.OldPath);
    }

    [Fact]
    public void RenamedFileTheBaselineNeverKnew_HasNothingToCompareWith()
    {
        var change = RenamedUnknownFile(@"C:\Docs\~tmp0001.tmp", Doc, RandomBytes(Size));

        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void FileRecreatedAtAPathWithABaselineEntry_IsComparedWithThatEntry()
    {
        var baseline = EntryOf(Doc, TextBytes(Size));

        var signal = Assert.Single(_detector.Inspect(Created(Doc, RandomBytes(Size), baseline)));

        Assert.IsType<EntropyIncreaseSignal>(signal);
    }

    [Fact]
    public void GenuinelyNewFile_GetsNoEntropySignal()
    {
        Assert.Empty(_detector.Inspect(Created(@"C:\Docs\new.bin", RandomBytes(Size))));
    }

    [Fact]
    public void BaselineEntryWithoutEntropy_IsSkipped()
    {
        var unreadable = EntryOf(Doc, TextBytes(Size)) with { ReadStatus = FileReadStatus.Locked, Sha256 = null, Entropy = null };
        var change = Modified(Doc, TextBytes(Size), RandomBytes(Size)) with { Baseline = unreadable };

        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void DeletedFile_IsIgnored()
    {
        Assert.Empty(_detector.Inspect(Deleted(Doc, EntryOf(Doc, TextBytes(Size)))));
    }

    [Fact]
    public void SeveralSmallChanges_AddUpBecauseTheBaselineStaysTheOriginal()
    {
        // Each step is compared with the same approved baseline, never with the previous step, so a slow attack is not "forgiven" step by step.
        var original = TextBytes(Size);
        var reported = new List<int>();

        foreach (var fraction in new[] { 0.1, 0.25, 0.4, 1.0 })
        {
            var change = Modified(Doc, original, PartlyEncrypted(original, fraction));
            reported.Add(_detector.Inspect(change).Count);
        }

        // Measured with this generated text (baseline 4.13 bits per byte): 10% encrypted gives 4.90, 25% gives 5.75, 40% gives 6.44, 100% gives 7.99.
        // With the placeholder of +2.0, the limit lies at about a third of the file.
        Assert.Equal([0, 0, 1, 1], reported);
    }

    [Fact]
    public void ConfiguredIncrease_IsUsed()
    {
        var change = Modified(Doc, TextBytes(Size), RandomBytes(Size));
        var strict = new EntropyIncreaseDetector(new DetectionSettings { EntropyIncrease = new EntropyIncreaseSettings { MinimumIncrease = 7 } });
        var lenient = new EntropyIncreaseDetector(new DetectionSettings { EntropyIncrease = new EntropyIncreaseSettings { MinimumIncrease = 0.5 } });

        Assert.Empty(strict.Inspect(change));
        Assert.Single(lenient.Inspect(change));
    }

    [Fact]
    public void Inspect_IsPure_TheSameChangeGivesTheSameAnswer()
    {
        var change = Modified(Doc, TextBytes(Size), RandomBytes(Size));
        var copy = change with { };

        var first = _detector.Inspect(change);
        var second = _detector.Inspect(change);

        Assert.Equal(first, second);
        Assert.Equal(copy, change);
    }
}
