using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Detection;

/// <summary>
/// The ransom-note detector: wildcard matching of the file name of created and renamed files. The patterns used here are made-up test data,
/// not FileGuard's configuration.
/// </summary>
public class RansomNoteDetectorTests
{
    private readonly RansomNoteDetector _detector = new(new DetectionSettings { RansomNotePatterns = ["*HOW?TO?DECRYPT*", "README*RECOVER*.txt"] });

    private static byte[] Content => TextBytes(500);

    [Theory]
    [InlineData(@"C:\Docs\HOW_TO_DECRYPT.txt", "*HOW?TO?DECRYPT*")]
    [InlineData(@"C:\Docs\how to decrypt your files.html", "*HOW?TO?DECRYPT*")]
    [InlineData(@"C:\Docs\Sub\!!!HOW-TO-DECRYPT!!!.txt", "*HOW?TO?DECRYPT*")]
    [InlineData(@"C:\Docs\README_RECOVER_FILES.txt", "README*RECOVER*.txt")]
    public void CreatedFileWithANoteLikeName_IsReported(string path, string expectedPattern)
    {
        var signal = Assert.IsType<RansomNoteSignal>(Assert.Single(_detector.Inspect(Created(path, Content))));

        Assert.Equal(path, signal.Path);
        Assert.Equal(expectedPattern, signal.Pattern);
        Assert.Equal(Now, signal.DetectedAt);
    }

    [Fact]
    public void Signal_CarriesTheOldPathOfARename()
    {
        var change = Renamed(@"C:\Docs\x.tmp", @"C:\Docs\HOW_TO_DECRYPT.txt", Content, Content);

        Assert.Equal(@"C:\Docs\x.tmp", Assert.Single(_detector.Inspect(change)).OldPath);
    }

    [Fact]
    public void FileRenamedToANoteLikeName_IsReported()
    {
        var change = Renamed(@"C:\Docs\x.tmp", @"C:\Docs\HOW_TO_DECRYPT.txt", Content, Content);

        Assert.Single(_detector.Inspect(change));
    }

    [Theory]
    [InlineData(@"C:\Docs\readme.txt")]
    [InlineData(@"C:\Docs\how_to_install.txt")]
    [InlineData(@"C:\Docs\decrypt.txt")]
    [InlineData(@"C:\Docs\report.docx")]
    public void OrdinaryFileNames_AreNotReported(string path)
    {
        Assert.Empty(_detector.Inspect(Created(path, Content)));
    }

    [Fact]
    public void OnlyTheFileNameIsMatched_NotTheDirectory()
    {
        Assert.Empty(_detector.Inspect(Created(@"C:\HOW_TO_DECRYPT\notes.txt", Content)));
    }

    [Fact]
    public void ModifiedAndDeletedFiles_AreNotInspected()
    {
        var path = @"C:\Docs\HOW_TO_DECRYPT.txt";

        Assert.Empty(_detector.Inspect(Modified(path, Content, Content)));
        Assert.Empty(_detector.Inspect(Deleted(path, EntryOf(path, Content))));
    }

    [Fact]
    public void FirstMatchingPatternIsReported_AndOnlyOneSignalIsReturned()
    {
        var detector = new RansomNoteDetector(new DetectionSettings { RansomNotePatterns = ["*DECRYPT*", "*HOW?TO*"] });

        var signal = Assert.IsType<RansomNoteSignal>(Assert.Single(detector.Inspect(Created(@"C:\Docs\HOW_TO_DECRYPT.txt", Content))));

        Assert.Equal("*DECRYPT*", signal.Pattern);
    }

    [Fact]
    public void WithoutConfiguredPatterns_NothingIsReported()
    {
        var detector = new RansomNoteDetector(new DetectionSettings());

        Assert.Empty(detector.Inspect(Created(@"C:\Docs\HOW_TO_DECRYPT.txt", Content)));
    }
}
