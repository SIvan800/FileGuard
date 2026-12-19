using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.UnitTests.Fakes;

namespace FileGuard.UnitTests.Services;

public class CreateBaselineServiceTests
{
    private static readonly DateTime FileTime = new(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private readonly InMemoryFileEnumerator _enumerator = new();
    private readonly ScriptedFileContentReader _reader = new();
    private readonly CreateBaselineService _service;

    public CreateBaselineServiceTests()
    {
        _service = new CreateBaselineService(_enumerator, _reader, new FixedTimeProvider(Now));
    }

    private static FileMetadata File(string path, long size = 100) => new(path, size, FileTime);

    private static FileReadResult Read(string hash, long size = 100, double entropy = 4.5) =>
        FileReadResult.Success(new FileFingerprint(hash, size, entropy));

    private void Scan(params FileMetadata[] files) =>
        _enumerator.Result = new FileScanResult(files, []);

    [Fact]
    public async Task ReadableFile_GetsItsHashEntropyAndSuffix()
    {
        Scan(File(@"C:\Docs\Report.docx", size: 90));
        _reader.Returns(@"C:\Docs\Report.docx", Read("abc123", size: 120, entropy: 7.5));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        var entry = Assert.Single(baseline.Entries);
        Assert.Equal(@"C:\Docs\Report.docx", entry.Path);
        Assert.Equal(".docx", entry.Suffix);
        Assert.Equal(FileReadStatus.Success, entry.ReadStatus);
        Assert.Equal("abc123", entry.Sha256);
        Assert.Equal(7.5, entry.Entropy);
        Assert.Equal(120, entry.SizeBytes); // the size of what was actually read
        Assert.Equal(FileTime, entry.LastWriteTimeUtc);
    }

    [Fact]
    public async Task OnlyFilesAtTheGivenCanaryPaths_AreFlaggedAsCanaries()
    {
        Scan(File(@"C:\Docs\Important-Notes.txt"), File(@"C:\Docs\report.docx"), File(@"C:\Docs\sub\Important-Notes.txt"));
        _reader.Returns(@"C:\Docs\Important-Notes.txt", Read("c"));
        _reader.Returns(@"C:\Docs\report.docx", Read("r"));
        _reader.Returns(@"C:\Docs\sub\Important-Notes.txt", Read("s"));

        var baseline = await _service.CreateAsync([@"C:\Docs"], [@"c:\docs\important-notes.txt"]); // the comparison ignores case, like Windows

        Assert.Equal(
            [@"C:\Docs\Important-Notes.txt"],
            baseline.Entries.Where(e => e.IsCanary).Select(e => e.Path));
        Assert.Equal(3, baseline.Entries.Count);
    }

    [Fact]
    public async Task WithoutCanaryPaths_NoEntryIsAFlaggedCanary()
    {
        Scan(File(@"C:\Docs\Important-Notes.txt"));
        _reader.Returns(@"C:\Docs\Important-Notes.txt", Read("c"));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        Assert.DoesNotContain(baseline.Entries, e => e.IsCanary);
    }

    [Theory]
    [InlineData(@"C:\Docs\PHOTO.JPG", ".jpg")]
    [InlineData(@"C:\Docs\archive.tar.gz", ".gz")]
    [InlineData(@"C:\Docs\README", "")]
    [InlineData(@"C:\Docs\.gitignore", ".gitignore")]
    public async Task Suffix_IsLowercaseWithADot_OrEmpty(string path, string expected)
    {
        Scan(File(path));
        _reader.Returns(path, Read("h"));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        Assert.Equal(expected, Assert.Single(baseline.Entries).Suffix);
    }

    [Theory]
    [InlineData(FileReadStatus.Locked)]
    [InlineData(FileReadStatus.AccessDenied)]
    [InlineData(FileReadStatus.Failed)]
    public async Task UnreadableFile_IsRecordedWithTheReason_AndWithoutHashOrEntropy(FileReadStatus status)
    {
        Scan(File(@"C:\Docs\busy.db", size: 777));
        _reader.Returns(@"C:\Docs\busy.db", FileReadResult.Failure(status));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        var entry = Assert.Single(baseline.Entries);
        Assert.Equal(status, entry.ReadStatus);
        Assert.Null(entry.Sha256);
        Assert.Null(entry.Entropy);
        Assert.Equal(777, entry.SizeBytes); // falls back to the size from the listing
        Assert.Equal(".db", entry.Suffix);
    }

    [Fact]
    public async Task FileThatDisappearedBeforeItWasRead_IsLeftOut()
    {
        Scan(File(@"C:\Docs\gone.tmp"), File(@"C:\Docs\kept.txt"));
        _reader.Returns(@"C:\Docs\gone.tmp", FileReadResult.Failure(FileReadStatus.NotFound));
        _reader.Returns(@"C:\Docs\kept.txt", Read("h"));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        Assert.Equal(@"C:\Docs\kept.txt", Assert.Single(baseline.Entries).Path);
    }

    [Fact]
    public async Task OneUnreadableFile_DoesNotStopTheOthers()
    {
        Scan(File(@"C:\Docs\a.txt"), File(@"C:\Docs\b.txt"), File(@"C:\Docs\c.txt"));
        _reader.Returns(@"C:\Docs\a.txt", Read("ha"));
        _reader.Returns(@"C:\Docs\b.txt", FileReadResult.Failure(FileReadStatus.Locked));
        _reader.Returns(@"C:\Docs\c.txt", Read("hc"));

        var baseline = await _service.CreateAsync([@"C:\Docs"], []);

        Assert.Equal(
            [FileReadStatus.Success, FileReadStatus.Locked, FileReadStatus.Success],
            baseline.Entries.Select(e => e.ReadStatus));
        Assert.Equal([@"C:\Docs\a.txt", @"C:\Docs\b.txt", @"C:\Docs\c.txt"], _reader.ReadPaths);
    }

    [Fact]
    public async Task Baseline_RecordsDirectoriesUnreadableDirectoriesAndTheTime()
    {
        var unreadable = new UnreadableDirectory(@"C:\Docs\secret", "Access denied");
        _enumerator.Result = new FileScanResult([], [unreadable]);

        var baseline = await _service.CreateAsync([@"C:\Docs", @"D:\Photos"], []);

        Assert.Equal([@"C:\Docs", @"D:\Photos"], baseline.MonitoredDirectories);
        Assert.Equal([unreadable], baseline.UnreadableDirectories);
        Assert.Equal(Now.UtcDateTime, baseline.CreatedUtc);
        Assert.Empty(baseline.Entries);
    }

    [Fact]
    public async Task TheMonitoredDirectories_AreGivenToTheFileLister()
    {
        await _service.CreateAsync([@"C:\Docs", @"D:\Photos"], []);

        Assert.Equal([@"C:\Docs", @"D:\Photos"], _enumerator.ScannedDirectories);
    }

    [Fact]
    public async Task CancelledToken_StopsTheBuild()
    {
        Scan(File(@"C:\Docs\a.txt"));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _service.CreateAsync([@"C:\Docs"], [], cancellation.Token));
    }
}
