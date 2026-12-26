using FileGuard.Core.Models;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static FileGuard.UnitTests.Fakes.TestData;

namespace FileGuard.UnitTests.Pipeline;

public class SuffixRenameGraceTests
{
    private const string Doc = @"C:\Docs\report.docx";
    private const string Backup = @"C:\Docs\~WRL0002.tmp";
    private const string NewVersion = @"C:\Docs\~WRD0000.tmp";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly ChangeTracker _tracker = new();
    private readonly SignalQueue _signals = new();
    private readonly ListLogger<SuffixRenameGrace> _logger = new();
    private readonly DetectionSettings _settings = new() { RenameGracePeriod = TimeSpan.FromSeconds(10) };
    private readonly SuffixRenameGrace _grace;

    public SuffixRenameGraceTests()
    {
        _tracker.Load(BaselineOf(Entry(Doc, "AAA")));
        _grace = new SuffixRenameGrace(_tracker, _signals, _settings, _time, _logger);
    }

    private SuspiciousSuffixSignal RenameOnly() =>
        new(Backup, _time.GetUtcNow(), ".tmp", ".docx", SuffixRules.ChangedOnRename, Doc);

    private bool Published() => _signals.Reader.TryPeek(out _);

    [Fact]
    public async Task Save_WhereTheOriginalNameComesBack_PublishesNothing()
    {
        // Word: the document is renamed to the backup name, then the new version takes the original name.
        _tracker.Apply(Backup, Doc, Ok("AAA"), _time.GetUtcNow());
        Assert.True(_grace.TryHold(RenameOnly(), "Suspicious suffix", CancellationToken.None));

        _tracker.Apply(Doc, NewVersion, Ok("BBB"), _time.GetUtcNow());
        _time.Advance(TimeSpan.FromSeconds(10));

        await Wait.UntilAsync(() => _logger.Messages.Any(m => m.StartsWith("Debug:")));
        Assert.False(Published());
        Assert.DoesNotContain(_logger.Messages, m => m.StartsWith("Warning:"));
    }

    [Fact]
    public async Task RenameWhereTheOriginalNameStaysEmpty_IsPublishedAfterTheWait()
    {
        _tracker.Apply(Backup, Doc, Ok("AAA"), _time.GetUtcNow());
        Assert.True(_grace.TryHold(RenameOnly(), "Suspicious suffix", CancellationToken.None));

        _time.Advance(TimeSpan.FromSeconds(10));

        await Wait.UntilAsync(Published);
        Assert.Contains("Warning: Suspicious suffix", _logger.Messages);
    }

    [Fact]
    public async Task HeldSignal_IsNotPublishedBeforeTheWaitIsOver()
    {
        _tracker.Apply(Backup, Doc, Ok("AAA"), _time.GetUtcNow());
        Assert.True(_grace.TryHold(RenameOnly(), "Suspicious suffix", CancellationToken.None));

        _time.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(100);

        Assert.False(Published());
    }

    [Fact]
    public void SuffixOnTheSuspiciousList_IsNeverHeld()
    {
        var signal = new SuspiciousSuffixSignal(
            @"C:\Docs\report.docx.locked", _time.GetUtcNow(), ".locked", ".docx",
            SuffixRules.OnSuspiciousList | SuffixRules.ChangedOnRename, Doc);

        Assert.False(_grace.TryHold(signal, "Suspicious suffix", CancellationToken.None));
    }

    [Fact]
    public void ACreatedFileWithoutAnOldPath_IsNeverHeld()
    {
        var signal = new SuspiciousSuffixSignal(@"C:\Docs\x.locky", _time.GetUtcNow(), ".locky", null, SuffixRules.OnSuspiciousList);

        Assert.False(_grace.TryHold(signal, "Suspicious suffix", CancellationToken.None));
    }

    [Fact]
    public void WithAGracePeriodOfZero_NothingIsHeld()
    {
        _settings.RenameGracePeriod = TimeSpan.Zero;

        Assert.False(_grace.TryHold(RenameOnly(), "Suspicious suffix", CancellationToken.None));
    }
}
