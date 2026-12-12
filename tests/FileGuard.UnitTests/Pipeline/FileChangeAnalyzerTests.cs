using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static FileGuard.UnitTests.Fakes.TestData;

namespace FileGuard.UnitTests.Pipeline;

public class FileChangeAnalyzerTests
{
    private const string Doc = @"C:\Docs\report.docx";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly ScriptedFileContentReader _reader = new();
    private readonly ChangeTracker _tracker = new();
    private readonly ReconciliationTrigger _trigger = new();
    private readonly ListLogger<FileChangeAnalyzer> _logger = new();
    private readonly AnalysisQueue _queue;
    private readonly FileChangeAnalyzer _analyzer;

    public FileChangeAnalyzerTests()
    {
        var settings = new FileGuardSettings
        {
            Pipeline = new PipelineSettings { MaxReadAttempts = 3, RetryDelay = TimeSpan.FromSeconds(1), MaxRetryDelay = TimeSpan.FromSeconds(30) },
        };

        _queue = new AnalysisQueue(_time);
        _tracker.Load(BaselineOf(Entry(Doc, "AAA")));
        _analyzer = new FileChangeAnalyzer(_queue, _reader, _tracker, new RetryPolicy(settings), _trigger, _time, _logger);
    }

    private static AnalysisRequest Request(string path = Doc, string? oldPath = null, int attempt = 0) =>
        new(path, oldPath, AnalysisSource.Live, attempt);

    [Fact]
    public async Task ChangedFile_IsReportedAsModified()
    {
        _reader.Returns(Doc, Ok("BBB"));

        var change = await _analyzer.ProcessAsync(Request());

        Assert.Equal(ChangeKind.Modified, change!.Kind);
        Assert.Equal(_time.GetUtcNow(), change.DetectedAt);
    }

    [Fact]
    public async Task UnchangedFile_ReportsNothing()
    {
        _reader.Returns(Doc, Ok("AAA"));

        Assert.Null(await _analyzer.ProcessAsync(Request()));
    }

    [Fact]
    public async Task DuplicateEvents_ReportTheChangeOnce()
    {
        _reader.Returns(Doc, Ok("BBB"));

        Assert.NotNull(await _analyzer.ProcessAsync(Request()));
        Assert.Null(await _analyzer.ProcessAsync(Request()));
    }

    [Fact]
    public async Task DeletedFile_IsReported()
    {
        _reader.Returns(Doc, Status(FileReadStatus.NotFound));

        var change = await _analyzer.ProcessAsync(Request());

        Assert.Equal(ChangeKind.Deleted, change!.Kind);
    }

    [Fact]
    public async Task LockedFile_IsRetriedLater_AndThenReported()
    {
        _reader.Returns(Doc, Status(FileReadStatus.Locked), Status(FileReadStatus.Locked), Ok("BBB"));

        Assert.Null(await _analyzer.ProcessAsync(Request()));
        Assert.Equal(1, _queue.PendingCount);

        _time.Advance(TimeSpan.FromSeconds(1));
        var retry1 = await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit);
        Assert.Equal(1, retry1.Attempt);
        Assert.Null(await _analyzer.ProcessAsync(retry1));

        _time.Advance(TimeSpan.FromSeconds(2));
        var retry2 = await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit);
        Assert.Equal(2, retry2.Attempt);
        var change = await _analyzer.ProcessAsync(retry2);

        Assert.Equal(ChangeKind.Modified, change!.Kind);
        Assert.Equal(0, _queue.PendingCount);
    }

    [Theory]
    [InlineData(FileReadStatus.Locked)]
    [InlineData(FileReadStatus.Unstable)]
    public async Task FileThatStaysUnreadable_IsGivenUpOn_WithAWarning(FileReadStatus status)
    {
        _reader.Returns(Doc, Status(status));

        var change = await _analyzer.ProcessAsync(Request(attempt: 2)); // the third and last allowed attempt

        Assert.Null(change);
        Assert.Equal(0, _queue.PendingCount);
        Assert.Contains(_logger.Messages, m => m.StartsWith("Warning") && m.Contains(Doc) && m.Contains("next scan"));
    }

    [Fact]
    public async Task UnstableFile_IsRetriedLikeALockedOne()
    {
        _reader.Returns(Doc, Status(FileReadStatus.Unstable));

        await _analyzer.ProcessAsync(Request());

        Assert.Equal(1, _queue.PendingCount);
    }

    [Theory]
    [InlineData(FileReadStatus.AccessDenied)]
    [InlineData(FileReadStatus.Failed)]
    public async Task OtherReadProblems_AreLoggedAndNotRetried(FileReadStatus status)
    {
        _reader.Returns(Doc, Status(status));

        Assert.Null(await _analyzer.ProcessAsync(Request()));

        Assert.Equal(0, _queue.PendingCount);
        Assert.Contains(_logger.Messages, m => m.StartsWith("Warning") && m.Contains(Doc));
    }

    [Fact]
    public async Task RenamedDirectory_RequestsAScan()
    {
        _reader.Returns(@"C:\Docs\NewName", Status(FileReadStatus.IsDirectory));

        await _analyzer.ProcessAsync(Request(@"C:\Docs\NewName", oldPath: @"C:\Docs\OldName"));

        Assert.Equal(ScanReasons.DirectoryRenamedOrDeleted, await _trigger.WaitAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit));
    }

    [Fact]
    public async Task ChangedEventOfADirectory_IsIgnored()
    {
        _reader.Returns(@"C:\Docs\Sub", Status(FileReadStatus.IsDirectory));

        await _analyzer.ProcessAsync(Request(@"C:\Docs\Sub"));

        await Wait.AssertStillWaitingAsync(_trigger.WaitAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task DeletedDirectory_RequestsAScan_BecauseItsFilesAreNotReportedIndividually()
    {
        _tracker.Load(BaselineOf(Entry(@"C:\Docs\Sub\a.txt", "AAA")));
        _reader.Returns(@"C:\Docs\Sub", Status(FileReadStatus.NotFound));

        var change = await _analyzer.ProcessAsync(Request(@"C:\Docs\Sub"));

        Assert.Null(change);
        Assert.Equal(ScanReasons.DirectoryRenamedOrDeleted, await _trigger.WaitAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit));
    }

    [Fact]
    public async Task TemporaryFileThatCameAndWent_ReportsNothingAndRequestsNoScan()
    {
        _reader.Returns(@"C:\Docs\~temp.tmp", Status(FileReadStatus.NotFound));

        Assert.Null(await _analyzer.ProcessAsync(Request(@"C:\Docs\~temp.tmp")));

        await Wait.AssertStillWaitingAsync(_trigger.WaitAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RenameWhoseNewPathIsAlreadyGone_ChecksTheOldPathInstead()
    {
        _reader.Returns(@"C:\Docs\new.docx", Status(FileReadStatus.NotFound));

        await _analyzer.ProcessAsync(Request(@"C:\Docs\new.docx", oldPath: Doc));

        var followUp = await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Limit);
        Assert.Equal(Doc, followUp.Path);
        Assert.Null(followUp.OldPath);
    }

    [Fact]
    public async Task RunningLoop_ReportsChangesToTheLog_AndSurvivesAProblemFile()
    {
        _reader.Returns(Doc, Ok("BBB"));
        using var cancellation = new CancellationTokenSource();
        var running = _analyzer.RunAsync(cancellation.Token);

        _queue.Enqueue(Request(@"C:\Docs\unscripted.bin")); // the reader answers NotFound, which is harmless
        _queue.Enqueue(Request());

        await Wait.UntilAsync(() => _logger.Messages.Any(m => m == $"Information: Modified: {Doc}"));
        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
    }

    [Fact]
    public async Task RunningLoop_ContinuesAfterAnUnexpectedError()
    {
        var throwing = new ThrowingReader(Doc);
        var analyzer = new FileChangeAnalyzer(_queue, throwing, _tracker, new RetryPolicy(new FileGuardSettings()), _trigger, _time, _logger);
        using var cancellation = new CancellationTokenSource();
        var running = analyzer.RunAsync(cancellation.Token);

        _queue.Enqueue(Request());
        await Wait.UntilAsync(() => _logger.Messages.Any(m => m.StartsWith("Error")));
        _queue.Enqueue(Request(@"C:\Docs\other.txt"));
        await Wait.UntilAsync(() => throwing.ReadCount >= 2);

        await cancellation.CancelAsync();
        await running.WaitAsync(Wait.Limit);
    }

    private sealed class ThrowingReader(string failingPath) : FileGuard.Core.Interfaces.IFileContentReader
    {
        private int _readCount;

        public int ReadCount => Volatile.Read(ref _readCount);

        public Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _readCount);
            return path == failingPath
                ? throw new InvalidOperationException("boom")
                : Task.FromResult(FileReadResult.Failure(FileReadStatus.NotFound));
        }
    }
}
