using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.UnitTests.Fakes;
using static FileGuard.UnitTests.Fakes.TestData;

namespace FileGuard.UnitTests.Services;

public class ChangeTrackerTests
{
    private const string Doc = @"C:\Docs\report.docx";
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static ChangeTracker TrackerWith(params BaselineEntry[] entries)
    {
        var tracker = new ChangeTracker();
        tracker.Load(BaselineOf(entries));
        return tracker;
    }

    [Fact]
    public void DifferentContent_IsModified_AndCarriesTheBaselineEntry()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        var change = tracker.Apply(Doc, null, Ok("BBB"), Now);

        Assert.NotNull(change);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.Equal(Doc, change.Path);
        Assert.Equal("BBB", change.Current!.Sha256);
        Assert.Equal("AAA", change.Baseline!.Sha256);
        Assert.Equal(Now, change.DetectedAt);
    }

    [Fact]
    public void ContentEqualToTheBaseline_IsNotAChange()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        Assert.Null(tracker.Apply(Doc, null, Ok("AAA"), Now));
    }

    [Fact]
    public void SameChangeReportedTwice_IsReportedOnce()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        Assert.NotNull(tracker.Apply(Doc, null, Ok("BBB"), Now));
        Assert.Null(tracker.Apply(Doc, null, Ok("BBB"), Now));
    }

    [Fact]
    public void FileBackToItsBaselineContent_IsReverted_ThenAChangeIsReportedAgain()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        tracker.Apply(Doc, null, Ok("BBB"), Now);

        Assert.Null(tracker.Apply(Doc, null, Ok("AAA"), Now)); // reverted
        Assert.NotNull(tracker.Apply(Doc, null, Ok("BBB"), Now)); // changed again
    }

    [Fact]
    public void FurtherChangeAfterAChange_IsReported()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        tracker.Apply(Doc, null, Ok("BBB"), Now);

        var change = tracker.Apply(Doc, null, Ok("CCC"), Now);

        Assert.Equal(ChangeKind.Modified, change!.Kind);
    }

    [Fact]
    public void FileThatIsGone_IsDeleted_OnlyOnce()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        var change = tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now);

        Assert.Equal(ChangeKind.Deleted, change!.Kind);
        Assert.Null(change.Current);
        Assert.Equal("AAA", change.Baseline!.Sha256);
        Assert.Null(tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now));
    }

    [Fact]
    public void MissingFileThatWasNeverKnown_IsIgnored()
    {
        var tracker = TrackerWith();

        Assert.Null(tracker.Apply(@"C:\Docs\~temp.tmp", null, Status(FileReadStatus.NotFound), Now));
    }

    [Fact]
    public void FileThatWasNeverKnown_IsCreated()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        var change = tracker.Apply(@"C:\Docs\new.txt", null, Ok("NNN"), Now);

        Assert.Equal(ChangeKind.Created, change!.Kind);
        Assert.Null(change.Baseline);
    }

    [Fact]
    public void DeletedFileThatReturnsWithItsOldContent_IsNotReportedAsNew()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now);

        Assert.Null(tracker.Apply(Doc, null, Ok("AAA"), Now));
    }

    [Fact]
    public void DeletedFileThatReturnsWithOtherContent_IsCreated()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now);

        Assert.Equal(ChangeKind.Created, tracker.Apply(Doc, null, Ok("ZZZ"), Now)!.Kind);
    }

    [Fact]
    public void RenameOfATrackedFile_IsRenamed_AndTheOldPathIsGone()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        var renamed = @"C:\Docs\report.docx.locked";

        var change = tracker.Apply(renamed, Doc, Ok("AAA"), Now);

        Assert.Equal(ChangeKind.Renamed, change!.Kind);
        Assert.Equal(renamed, change.Path);
        Assert.Equal(Doc, change.OldPath);
        Assert.Equal("AAA", change.Baseline!.Sha256);
        Assert.Null(tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now)); // already accounted for
    }

    [Fact]
    public void RenameFromAnUnknownPath_IsTreatedAsANewFile()
    {
        var tracker = TrackerWith();

        var change = tracker.Apply(@"C:\Docs\report.docx", @"C:\Docs\~WRD0001.tmp", Ok("AAA"), Now);

        Assert.Equal(ChangeKind.Created, change!.Kind);
    }

    [Fact]
    public void FileThatWasUnreadableInTheBaseline_IsOnlyRecordedOnItsFirstRead()
    {
        var tracker = TrackerWith(Entry(Doc, sha: null));

        Assert.Null(tracker.Apply(Doc, null, Ok("AAA"), Now));
        Assert.Equal(ChangeKind.Modified, tracker.Apply(Doc, null, Ok("BBB"), Now)!.Kind);
    }

    [Theory]
    [InlineData(FileReadStatus.Locked)]
    [InlineData(FileReadStatus.Unstable)]
    [InlineData(FileReadStatus.AccessDenied)]
    [InlineData(FileReadStatus.Failed)]
    [InlineData(FileReadStatus.IsDirectory)]
    public void ReadsThatSayNothingAboutTheFile_ChangeNothing(FileReadStatus status)
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        Assert.Null(tracker.Apply(Doc, null, Status(status), Now));
        Assert.Null(tracker.Apply(Doc, null, Ok("AAA"), Now)); // still in its known state
    }

    [Fact]
    public void KnownFilesUnderADirectory_AreRecognised()
    {
        var tracker = TrackerWith(Entry(@"C:\Docs\Sub\a.txt", "AAA"));

        Assert.True(tracker.HasKnownFilesUnder(@"C:\Docs\Sub"));
        Assert.True(tracker.HasKnownFilesUnder(@"c:\docs\sub\"));
        Assert.True(tracker.HasKnownFilesUnder(@"C:\Docs"));
        Assert.False(tracker.HasKnownFilesUnder(@"C:\Docs\Su"));
        Assert.False(tracker.HasKnownFilesUnder(@"C:\Other"));
    }

    [Fact]
    public void DeletedFilesAreNotCountedAsKnownFiles()
    {
        var tracker = TrackerWith(Entry(@"C:\Docs\Sub\a.txt", "AAA"));
        tracker.Apply(@"C:\Docs\Sub\a.txt", null, Status(FileReadStatus.NotFound), Now);

        Assert.False(tracker.HasKnownFilesUnder(@"C:\Docs\Sub"));
    }

    // ---- choosing what a scan should re-check ----

    private static FileScanResult Listing(IEnumerable<FileMetadata> files, params UnreadableDirectory[] unreadable) =>
        new([.. files], unreadable);

    private static FileMetadata Listed(string path, long size = 10, DateTime? lastWrite = null) =>
        new(path, size, lastWrite ?? Time1);

    [Fact]
    public void UnchangedListing_NeedsNoRecheck()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        Assert.Empty(tracker.FindPathsToRecheck(Listing([Listed(Doc)]), fullRehash: false));
    }

    [Fact]
    public void NewFile_NeedsARecheck()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));

        var paths = tracker.FindPathsToRecheck(Listing([Listed(Doc), Listed(@"C:\Docs\new.txt")]), fullRehash: false);

        Assert.Equal([@"C:\Docs\new.txt"], paths);
    }

    [Fact]
    public void DifferentSize_OrDifferentModificationTime_NeedsARecheck()
    {
        var tracker = TrackerWith(Entry(@"C:\Docs\size.txt", "A"), Entry(@"C:\Docs\time.txt", "B"));

        var paths = tracker.FindPathsToRecheck(
            Listing([Listed(@"C:\Docs\size.txt", size: 99), Listed(@"C:\Docs\time.txt", lastWrite: Time2)]), fullRehash: false);

        Assert.Equal(2, paths.Count);
    }

    [Fact]
    public void MissingFile_NeedsARecheck()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"), Entry(@"C:\Docs\gone.txt", "BBB"));

        var paths = tracker.FindPathsToRecheck(Listing([Listed(Doc)]), fullRehash: false);

        Assert.Equal([@"C:\Docs\gone.txt"], paths);
    }

    [Fact]
    public void FileAlreadyReportedAsGone_IsNotRecheckedAgain()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"));
        tracker.Apply(Doc, null, Status(FileReadStatus.NotFound), Now);

        Assert.Empty(tracker.FindPathsToRecheck(Listing([]), fullRehash: false));
    }

    [Fact]
    public void MissingFileInADirectoryThatCouldNotBeListed_IsNotRechecked()
    {
        var tracker = TrackerWith(Entry(@"C:\Docs\Secret\a.txt", "AAA"), Entry(@"C:\Docs\gone.txt", "BBB"));

        var paths = tracker.FindPathsToRecheck(
            Listing([], new UnreadableDirectory(@"C:\Docs\Secret", "Access denied")), fullRehash: false);

        Assert.Equal([@"C:\Docs\gone.txt"], paths);
    }

    [Fact]
    public void FullRehash_RechecksEveryListedFile()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA"), Entry(@"C:\Docs\b.txt", "BBB"));

        var paths = tracker.FindPathsToRecheck(Listing([Listed(Doc), Listed(@"C:\Docs\b.txt")]), fullRehash: true);

        Assert.Equal(2, paths.Count);
    }

    [Fact]
    public void FileThatWasReadAfterAChange_IsNotRecheckedByTheNextCheapScan()
    {
        var tracker = TrackerWith(Entry(Doc, "AAA", size: 10, lastWrite: Time1));
        tracker.Apply(Doc, null, Ok("BBB", size: 20, lastWrite: Time2), Now);

        var paths = tracker.FindPathsToRecheck(Listing([Listed(Doc, size: 20, lastWrite: Time2)]), fullRehash: false);

        Assert.Empty(paths);
    }
}
