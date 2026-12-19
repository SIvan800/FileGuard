using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Detection;

/// <summary>
/// The suffix detector's two rules (a listed suffix on a created or renamed file; a changed suffix on a rename of a known file),
/// including the situations that must stay quiet: a program's temporary file renamed while saving, a file that only moved,
/// and changes of the wrong type. The suffixes used here are made-up test data, not FileGuard's configuration.
/// </summary>
public class SuffixDetectorTests
{
    private const string Doc = @"C:\Docs\report.docx";

    private readonly SuffixDetector _detector = new(new DetectionSettings { SuspiciousSuffixes = [".locked", ".wncry"] });

    private static byte[] Content => TextBytes(2000);

    [Fact]
    public void CreatedFileWithAListedSuffix_IsReported()
    {
        var signal = Assert.IsType<SuspiciousSuffixSignal>(Assert.Single(_detector.Inspect(Created(@"C:\Docs\a.wncry", Content))));

        Assert.Equal(@"C:\Docs\a.wncry", signal.Path);
        Assert.Equal(".wncry", signal.Suffix);
        Assert.Null(signal.OldSuffix);
        Assert.Equal(SuffixRules.OnSuspiciousList, signal.MatchedRules);
    }

    [Theory]
    [InlineData(@"C:\Docs\a.LOCKED")]
    [InlineData(@"C:\Docs\a.Locked")]
    public void SuffixesAreComparedWithoutRegardToCase(string path)
    {
        Assert.Single(_detector.Inspect(Created(path, Content)));
    }

    [Fact]
    public void KnownFileRenamedToAListedSuffix_GivesOneSignalWithBothReasons()
    {
        var change = Renamed(Doc, Doc + ".locked", Content, Content);

        var signal = Assert.IsType<SuspiciousSuffixSignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(".locked", signal.Suffix);
        Assert.Equal(".docx", signal.OldSuffix);
        Assert.Equal(SuffixRules.OnSuspiciousList | SuffixRules.ChangedOnRename, signal.MatchedRules);
    }

    [Fact]
    public void Signal_CarriesTheOldPathOfARename()
    {
        var signal = Assert.Single(_detector.Inspect(Renamed(Doc, Doc + ".locked", Content, Content)));

        Assert.Equal(Doc, signal.OldPath);
        Assert.Null(Assert.Single(_detector.Inspect(Created(@"C:\Docs\a.locked", Content))).OldPath);
    }

    [Fact]
    public void KnownFileRenamedToAnotherSuffix_IsReportedAsAChangedSuffix()
    {
        var signal = Assert.IsType<SuspiciousSuffixSignal>(
            Assert.Single(_detector.Inspect(Renamed(@"C:\Docs\notes.txt", @"C:\Docs\notes.xyz123", Content, Content))));

        Assert.Equal(SuffixRules.ChangedOnRename, signal.MatchedRules);
        Assert.Equal(".txt", signal.OldSuffix);
    }

    [Fact]
    public void ProgramsTemporaryFileRenamedWhileSaving_StaysQuiet()
    {
        // Word and others write ~WRD0001.tmp and rename it to the document. The baseline never knew the temporary file.
        var change = RenamedUnknownFile(@"C:\Docs\~WRD0001.tmp", Doc, Content);

        Assert.Empty(_detector.Inspect(change));
    }

    [Fact]
    public void UnknownFileRenamedToAListedSuffix_IsReportedOnlyForTheList()
    {
        var change = RenamedUnknownFile(@"C:\Docs\x.tmp", @"C:\Docs\x.locked", Content);

        var signal = Assert.IsType<SuspiciousSuffixSignal>(Assert.Single(_detector.Inspect(change)));

        Assert.Equal(SuffixRules.OnSuspiciousList, signal.MatchedRules);
        Assert.Null(signal.OldSuffix);
    }

    [Fact]
    public void FileMovedToAnotherDirectoryWithTheSameSuffix_IsNotReported()
    {
        Assert.Empty(_detector.Inspect(Renamed(Doc, @"C:\Docs\Archive\report.docx", Content, Content)));
    }

    [Fact]
    public void RenameThatOnlyChangesTheCaseOfTheSuffix_IsNotReported()
    {
        Assert.Empty(_detector.Inspect(Renamed(Doc, @"C:\Docs\report.DOCX", Content, Content)));
    }

    [Fact]
    public void CreatedFileWithAnOrdinarySuffix_IsNotReported()
    {
        Assert.Empty(_detector.Inspect(Created(@"C:\Docs\new.txt", Content)));
        Assert.Empty(_detector.Inspect(Created(@"C:\Docs\README", Content)));
    }

    [Fact]
    public void OnlyTheLastSuffixCounts()
    {
        // A documented limit: the listed suffix must be the last one. "a.locked.txt" ends in ".txt".
        Assert.Empty(_detector.Inspect(Created(@"C:\Docs\a.locked.txt", Content)));
    }

    [Fact]
    public void ModifiedAndDeletedFiles_AreNotInspected()
    {
        var modified = Modified(@"C:\Docs\a.locked", Content, Content);

        Assert.Empty(_detector.Inspect(modified));
        Assert.Empty(_detector.Inspect(Deleted(@"C:\Docs\a.locked", EntryOf(@"C:\Docs\a.locked", Content))));
    }

    [Fact]
    public void WithoutAConfiguredList_OnlyTheRenameRuleCanFire()
    {
        var detector = new SuffixDetector(new DetectionSettings());

        Assert.Empty(detector.Inspect(Created(@"C:\Docs\a.locked", Content)));
        Assert.Single(detector.Inspect(Renamed(Doc, Doc + ".locked", Content, Content)));
    }
}
