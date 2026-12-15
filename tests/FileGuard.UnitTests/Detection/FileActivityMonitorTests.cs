using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using FileGuard.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using static FileGuard.Core.Models.FileSystemEventType;

namespace FileGuard.UnitTests.Detection;

public class FileActivityMonitorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    private static FileSystemEvent Event(FileSystemEventType type, string path, double seconds) =>
        new(type, path, null, At(seconds));

    private static FileActivityMonitor MonitorWith(params (double WindowSeconds, int Threshold)[] rules) =>
        MonitorWith(NullLogger<FileActivityMonitor>.Instance, rules);

    private static FileActivityMonitor MonitorWith(Microsoft.Extensions.Logging.ILogger<FileActivityMonitor> logger, params (double WindowSeconds, int Threshold)[] rules) =>
        new(new FileGuardSettings
        {
            FileActivity = new FileActivitySettings
            {
                Rules = [.. rules.Select(rule => new FileActivityRule { Window = TimeSpan.FromSeconds(rule.WindowSeconds), Threshold = rule.Threshold })],
            },
        }, logger);

    private static List<FileActivitySignal> Feed(FileActivityMonitor monitor, IEnumerable<FileSystemEvent> events) =>
        [.. events.SelectMany(monitor.Record)];

    // The two windows of the default settings, with their placeholder limits.
    private static FileActivityMonitor DefaultMonitor() =>
        new(new FileGuardSettings(), NullLogger<FileActivityMonitor>.Instance);

    // ---- the scenarios of the design document (10-second and 5-minute windows) ----

    [Fact]
    public void ScenarioA_SavingAWordDocumentTwice_RaisesNothing()
    {
        // One save: create a temp file, change it twice, rename the document away, rename the temp file into place, change, delete the old one.
        IEnumerable<FileSystemEvent> OneSave(double t) =>
        [
            Event(Created, @"C:\Docs\~WRD0000.tmp", t),
            Event(Changed, @"C:\Docs\~WRD0000.tmp", t + 0.1),
            Event(Changed, @"C:\Docs\~WRD0000.tmp", t + 0.2),
            Event(Renamed, @"C:\Docs\~WRL0001.tmp", t + 0.3),
            Event(Renamed, @"C:\Docs\report.docx", t + 0.4),
            Event(Changed, @"C:\Docs\report.docx", t + 0.5),
            Event(Deleted, @"C:\Docs\~WRL0001.tmp", t + 0.6),
        ];

        var signals = Feed(DefaultMonitor(), OneSave(0).Concat(OneSave(5)));

        Assert.Empty(signals);
    }

    [Fact]
    public void ScenarioB_CopyingOneLargeFile_RaisesNothing()
    {
        var events = new[] { Event(Created, @"D:\video.mp4", 0) }
            .Concat(Enumerable.Range(1, 600).Select(i => Event(Changed, @"D:\video.mp4", i * 0.01)));

        Assert.Empty(Feed(DefaultMonitor(), events));
    }

    [Fact]
    public void ScenarioC_EncryptingFiftyFilesAndRenamingThemInTenSeconds_RaisesTheShortWindowSignal()
    {
        var events = Enumerable.Range(0, 50).SelectMany(i => new[]
        {
            Event(Changed, $@"C:\Docs\file{i}.docx", i * 0.15),
            Event(Renamed, $@"C:\Docs\file{i}.docx.locked", i * 0.15 + 0.05),
        });

        var signals = Feed(DefaultMonitor(), events);

        var signal = Assert.Single(signals);
        Assert.Equal(TimeSpan.FromSeconds(10), signal.Window);
        Assert.Equal(50, signal.Threshold);
        Assert.Equal(50, signal.DistinctFiles);
    }

    [Fact]
    public void ScenarioD_ExtractingTwoHundredPhotos_RaisesBothWindowSignals()
    {
        // The rate alone cannot tell this from an attack; the other evidence (no baseline entry, no suspicious extension) has to.
        var events = Enumerable.Range(0, 200).SelectMany(i => new[]
        {
            Event(Created, $@"C:\Pictures\img{i}.jpg", i * 0.04),
            Event(Changed, $@"C:\Pictures\img{i}.jpg", i * 0.04 + 0.01),
        });

        var signals = Feed(DefaultMonitor(), events);

        Assert.Equal(2, signals.Count);
        Assert.Contains(signals, s => s.Window == TimeSpan.FromSeconds(10));
        Assert.Contains(signals, s => s.Window == TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void ScenarioE_SlowRansomware_IsMissedByTheShortWindow_ButCaughtByTheLongOne()
    {
        // One file every two seconds for ten minutes: never more than about five files in ten seconds,
        // but 150 files within five minutes.
        var events = Enumerable.Range(0, 300).Select(i => Event(Changed, $@"C:\Docs\file{i}.docx", i * 2.0));

        var signals = Feed(DefaultMonitor(), events);

        var signal = Assert.Single(signals); // raised once, although the activity continues
        Assert.Equal(TimeSpan.FromMinutes(5), signal.Window);
        Assert.Equal(150, signal.DistinctFiles);
    }

    // ---- how signals behave ----

    [Fact]
    public void BelowTheLimit_NothingIsRaised_AtTheLimit_ASignalIs()
    {
        var monitor = MonitorWith((10, 3));

        Assert.Empty(monitor.Record(Event(Changed, @"C:\1.txt", 0)));
        Assert.Empty(monitor.Record(Event(Changed, @"C:\2.txt", 0.1)));
        Assert.Single(monitor.Record(Event(Changed, @"C:\3.txt", 0.2)));
    }

    [Fact]
    public void WhileTheCountStaysAbove_NoFurtherSignalIsRaised()
    {
        var monitor = MonitorWith((10, 3));

        var signals = Feed(monitor, Enumerable.Range(0, 10).Select(i => Event(Changed, $@"C:\{i}.txt", i * 0.1)));

        Assert.Single(signals);
    }

    [Fact]
    public void AfterTheCountFallsBelow_ANewBurstRaisesANewSignal()
    {
        var monitor = MonitorWith((10, 3));
        var firstBurst = Enumerable.Range(0, 5).Select(i => Event(Changed, $@"C:\a{i}.txt", i * 0.1));
        var secondBurst = Enumerable.Range(0, 5).Select(i => Event(Changed, $@"C:\b{i}.txt", 100 + i * 0.1));

        var signals = Feed(monitor, firstBurst.Concat(secondBurst));

        Assert.Equal(2, signals.Count);
    }

    [Fact]
    public void EitherWindowAlone_IsEnoughForASignal()
    {
        var shortWindowOnly = Feed(MonitorWith((10, 3), (300, 1000)), Enumerable.Range(0, 3).Select(i => Event(Changed, $@"C:\{i}.txt", i)));
        var longWindowOnly = Feed(MonitorWith((10, 1000), (300, 3)), Enumerable.Range(0, 3).Select(i => Event(Changed, $@"C:\{i}.txt", i * 20)));

        Assert.Equal(TimeSpan.FromSeconds(10), Assert.Single(shortWindowOnly).Window);
        Assert.Equal(TimeSpan.FromSeconds(300), Assert.Single(longWindowOnly).Window);
    }

    [Fact]
    public void BothWindowsCrossingTogether_GiveTwoSignals()
    {
        var signals = Feed(MonitorWith((10, 3), (300, 3)), Enumerable.Range(0, 3).Select(i => Event(Changed, $@"C:\{i}.txt", i)));

        Assert.Equal(2, signals.Count);
    }

    [Fact]
    public void ActivityInDifferentDirectories_IsCountedTogether()
    {
        var monitor = MonitorWith((10, 3));

        var signals = Feed(monitor,
        [
            Event(Changed, @"C:\Docs\a.txt", 0),
            Event(Changed, @"D:\Photos\b.jpg", 1),
            Event(Changed, @"E:\Work\c.xlsx", 2),
        ]);

        Assert.Single(signals);
    }

    [Fact]
    public void RepeatedEventsOnOneFile_DoNotRaiseASignal()
    {
        var monitor = MonitorWith((10, 3));

        var signals = Feed(monitor, Enumerable.Range(0, 500).Select(i => Event(Changed, @"C:\big.iso", i * 0.01)));

        Assert.Empty(signals);
    }

    [Fact]
    public void Signal_CarriesTheEvidence()
    {
        var monitor = MonitorWith((10, 4));

        var signal = Assert.Single(Feed(monitor,
        [
            Event(Created, @"C:\a.txt", 0),
            Event(Changed, @"C:\b.txt", 1),
            Event(Renamed, @"C:\c.txt", 2),
            Event(Deleted, @"C:\d.txt", 3),
        ]));

        Assert.Equal(TimeSpan.FromSeconds(10), signal.Window);
        Assert.Equal(4, signal.Threshold);
        Assert.Equal(4, signal.DistinctFiles);
        Assert.Equal(1, signal.FilesByType[Created]);
        Assert.Equal(1, signal.FilesByType[Changed]);
        Assert.Equal(1, signal.FilesByType[Renamed]);
        Assert.Equal(1, signal.FilesByType[Deleted]);
        Assert.Equal([@"C:\a.txt", @"C:\b.txt", @"C:\c.txt", @"C:\d.txt"], signal.SamplePaths);
        Assert.Equal(At(3), signal.DetectedAt);
    }

    [Fact]
    public void SamplePaths_AreLimitedToFifty()
    {
        var monitor = MonitorWith((100, 80));

        var signal = Assert.Single(Feed(monitor, Enumerable.Range(0, 80).Select(i => Event(Changed, $@"C:\{i}.txt", i * 0.1))));

        Assert.Equal(80, signal.DistinctFiles);
        Assert.Equal(FileActivityMonitor.MaxSamplePaths, signal.SamplePaths.Count);
    }

    [Fact]
    public void ARenameIsCountedUnderItsNewPath()
    {
        var monitor = MonitorWith((10, 2));

        var signal = Assert.Single(Feed(monitor,
        [
            new FileSystemEvent(Renamed, @"C:\a.docx.locked", @"C:\a.docx", At(0)),
            new FileSystemEvent(Renamed, @"C:\b.docx.locked", @"C:\b.docx", At(1)),
        ]));

        Assert.Equal([@"C:\a.docx.locked", @"C:\b.docx.locked"], signal.SamplePaths);
    }

    // ---- measurement support ----

    [Fact]
    public void NewPeaks_AreLoggedAtDebugLevel_ForCalibration()
    {
        var logger = new ListLogger<FileActivityMonitor>();
        var monitor = MonitorWith(logger, (10, 1000));

        Feed(monitor, Enumerable.Range(0, 3).Select(i => Event(Changed, $@"C:\{i}.txt", i)));
        monitor.Record(Event(Changed, @"C:\0.txt", 3)); // not a new peak

        Assert.Equal(3, logger.Messages.Count);
        Assert.Contains("peak in the 10 s window: 3 different files", logger.Messages[2]);
        Assert.Contains("raw events 3", logger.Messages[2]);
    }

    [Fact]
    public void WithNoRules_NothingHappens()
    {
        var monitor = new FileActivityMonitor(
            new FileGuardSettings { FileActivity = new FileActivitySettings { Rules = [] } }, NullLogger<FileActivityMonitor>.Instance);

        Assert.Empty(monitor.Record(Event(Changed, @"C:\a.txt", 0)));
    }
}
