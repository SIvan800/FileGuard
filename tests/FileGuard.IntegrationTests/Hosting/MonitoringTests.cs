using FileGuard.Cli.Composition;
using FileGuard.Cli.Hosting;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// The Week 2 demo in automated form: the real FileGuard (real watchers, queues, analyzer and scans) running on real temporary directories,
/// with the console messages captured. Each test takes a baseline, starts the monitoring, makes a change the way a user or a program would,
/// and waits for the matching message.
/// </summary>
public sealed class MonitoringTests : IAsyncDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CapturingLoggerProvider _log = new();
    private readonly CollectingAlertSink _alerts = new();
    private ServiceProvider? _services;
    private IHostedService? _monitor;

    private FileGuardSettings SettingsFor(params string[] monitored) => new()
    {
        MonitoredDirectories = [.. monitored],
        BaselineDirectory = _temp.Combine("baseline"),
        Pipeline = new PipelineSettings
        {
            MaxReadAttempts = 40,
            RetryDelay = TimeSpan.FromMilliseconds(50),
            MaxRetryDelay = TimeSpan.FromMilliseconds(100),
            WatcherRestartDelay = TimeSpan.FromMilliseconds(200),
        },
        Reconciliation = new ReconciliationSettings
        {
            FullRehashOnStartup = true,
            MetadataScanInterval = TimeSpan.FromSeconds(1),
            FullRehashInterval = TimeSpan.FromHours(1),
            MinimumGapBetweenScans = TimeSpan.FromMilliseconds(100),
        },
    };

    // Takes the baseline of the current state of the directory, exactly as the first run of FileGuard would.
    private async Task<Cli.Hosting.StartupResult> TakeBaselineAsync(FileGuardSettings settings)
    {
        _services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(_log).SetMinimumLevel(LogLevel.Debug))
            .AddFileGuard(settings)
            .AddSingleton<IAlertSink>(_alerts) // next to the console and the log file, so a test can see what the user was told
            .BuildServiceProvider();

        var result = await _services.GetRequiredService<StartupRunner>().RunAsync(false, new StringWriter());
        Assert.Equal(StartupRunner.Success, result.ExitCode);
        return result;
    }

    private async Task StartMonitoringAsync(Cli.Hosting.StartupResult startup)
    {
        _services!.GetRequiredService<ChangeTracker>().Load(startup.Baseline!);
        _monitor = _services!.GetServices<IHostedService>().Single();
        await _monitor.StartAsync(CancellationToken.None);
    }

    // Waits until the startup scan has finished and the analyzer has worked through everything it queued.
    // A change made before that point can be seen by the scan and by the watcher at the same time, and then it is reported
    // as whatever was noticed first (for example "Deleted" and "Created" instead of "Renamed"); tests of exact wording wait for this first.
    private async Task WaitForStartupToSettleAsync()
    {
        var queue = _services!.GetRequiredService<FileGuard.Core.Pipeline.AnalysisQueue>();
        await Eventually.TrueAsync(() => _log.Contains("Scan finished") && queue.PendingCount == 0, "the startup scan to finish and its work to be analysed");
        await Task.Delay(300);
    }

    public async ValueTask DisposeAsync()
    {
        if (_monitor is not null)
        {
            await _monitor.StopAsync(CancellationToken.None);
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        _temp.Dispose();
    }

    [Fact]
    public async Task ModifiedFile_IsReported()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await File.WriteAllTextAsync(file, "something completely different");

        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "a Modified message for the file");
    }

    [Fact]
    public async Task NewFile_IsReported()
    {
        _temp.CreateDirectory("monitored");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);

        var file = _temp.CreateFile(@"monitored\new.txt", "hello");

        await Eventually.TrueAsync(() => _log.Contains($"Created: {file}"), "a Created message for the file");
    }

    [Fact]
    public async Task DeletedFile_IsReported()
    {
        var file = _temp.CreateFile(@"monitored\report.txt");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);

        File.Delete(file);

        await Eventually.TrueAsync(() => _log.Contains($"Deleted: {file}"), "a Deleted message for the file");
    }

    [Fact]
    public async Task RenamedFile_IsReported()
    {
        var oldPath = _temp.CreateFile(@"monitored\report.docx");
        var newPath = _temp.Combine(@"monitored\report.docx.locked");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        File.Move(oldPath, newPath);

        await Eventually.TrueAsync(() => _log.Contains($"Renamed: {oldPath} -> {newPath}"), "a Renamed message");
    }

    [Fact]
    public async Task RewritingAFileWithTheSameContent_IsNotAChange()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "same");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await File.WriteAllTextAsync(file, "same");

        await Eventually.StaysFalseAsync(() => _log.Contains("Modified:"), TimeSpan.FromSeconds(1.5), "identical content is not a change");
    }

    [Fact]
    public async Task ChangeMadeWhileFileGuardWasNotRunning_IsFoundByTheStartupScan()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));

        // FileGuard is "off": the monitoring has not been started yet.
        await File.WriteAllTextAsync(file, "changed while FileGuard was off");
        var added = _temp.CreateFile(@"monitored\added-while-off.txt");
        await StartMonitoringAsync(startup);

        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the startup scan to find the modified file");
        await Eventually.TrueAsync(() => _log.Contains($"Created: {added}"), "the startup scan to find the added file");
    }

    [Fact]
    public async Task FileMissingAtStartup_IsReportedAsDeleted()
    {
        var file = _temp.CreateFile(@"monitored\report.txt");
        _temp.CreateFile(@"monitored\other.txt");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        File.Delete(file);

        await StartMonitoringAsync(startup);

        await Eventually.TrueAsync(() => _log.Contains($"Deleted: {file}"), "the startup scan to find the deleted file");
    }

    [Fact]
    public async Task LockedFile_IsRetriedUntilItCanBeRead()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        // Another program changes the file and keeps it locked for a moment.
        await using (var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await held.WriteAsync("new content written by another program"u8.ToArray());
            await held.FlushAsync();
            await Task.Delay(500);
            Assert.False(_log.Contains($"Modified: {file}"), "a locked file cannot be verified yet");
        }

        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the retry to succeed once the lock was released");
    }

    [Fact]
    public async Task ChangeInASubdirectory_IsReported()
    {
        var file = _temp.CreateFile(@"monitored\deep\deeper\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);

        await File.WriteAllTextAsync(file, "changed deep inside");

        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "a Modified message for the nested file");
    }

    [Fact]
    public async Task DeletingADirectory_ReportsItsFilesAsDeleted_ThroughAScan()
    {
        var first = _temp.CreateFile(@"monitored\sub\a.txt");
        var second = _temp.CreateFile(@"monitored\sub\b.txt");
        _temp.CreateFile(@"monitored\keep.txt");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        Directory.Delete(_temp.Combine(@"monitored\sub"), recursive: true);

        await Eventually.TrueAsync(() => _log.Contains($"Deleted: {first}") && _log.Contains($"Deleted: {second}"),
            "both files of the deleted directory to be reported");
    }

    [Fact]
    public async Task StoppingTheMonitor_StopsReporting()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await _monitor!.StopAsync(CancellationToken.None);
        await File.WriteAllTextAsync(file, "changed after stopping");

        await Eventually.StaysFalseAsync(() => _log.Contains("Modified:"), TimeSpan.FromSeconds(1.5), "nothing is reported after stopping");
    }

    [Fact]
    public async Task ManyFilesInAShortTime_RaiseAFileActivityWarning()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.FileActivity.Rules = [new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 6 }];
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);

        for (var i = 0; i < 8; i++)
        {
            _temp.CreateFile($@"monitored\burst{i}.txt", $"file number {i}");
        }

        await Eventually.TrueAsync(() => _log.Contains("Warning: File activity:") && _log.Contains("(limit 6)"), "a file activity warning");
    }

    private static string Document(int size)
    {
        var text = new System.Text.StringBuilder();
        while (text.Length < size)
        {
            text.Append("The quarterly report shows that revenue grew in every region while costs stayed flat. ");
        }

        return text.ToString(0, size);
    }

    [Fact]
    public async Task DocumentOverwrittenWithRandomBytes_RaisesAnEntropyWarning()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", Document(20_000));
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await File.WriteAllBytesAsync(file, System.Security.Cryptography.RandomNumberGenerator.GetBytes(20_000));

        await Eventually.TrueAsync(() => _log.Contains($"Warning: Entropy increase: {Path.GetFileName(file)} ("), "an entropy warning for the file");
    }

    [Fact]
    public async Task OrdinaryEditToADocument_RaisesNoDetectorWarning()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", Document(20_000));
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await File.WriteAllTextAsync(file, Document(20_500));
        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the edit to be reported");

        await Eventually.StaysFalseAsync(
            () => _log.Contains("Entropy increase:") || _log.Contains("Suspicious suffix:") || _log.Contains("Ransom-note"),
            TimeSpan.FromSeconds(1), "an ordinary edit is not evidence of anything");
    }

    [Fact]
    public async Task EncryptedAndRenamedFile_RaisesEntropyAndSuffixWarnings_AndTheNoteRaisesANoteWarning()
    {
        var oldPath = _temp.CreateFile(@"monitored\budget.txt", Document(20_000));
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.Detection.SuspiciousSuffixes = [".locked"];
        settings.Detection.RansomNotePatterns = ["*HOW?TO?DECRYPT*"];
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        // What ransomware does: encrypt the content, rename the file, leave a note.
        // Each step waits for its report, so the analyzer always sees the file where the event says it is.
        await File.WriteAllBytesAsync(oldPath, System.Security.Cryptography.RandomNumberGenerator.GetBytes(20_000));
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Entropy increase: {Path.GetFileName(oldPath)} ("), "an entropy warning for the encrypted file");

        var newPath = _temp.Combine(@"monitored\budget.txt.locked");
        File.Move(oldPath, newPath);
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Suspicious suffix: {Path.GetFileName(newPath)} ("), "a suffix warning for the renamed file");

        var note = _temp.CreateFile(@"monitored\HOW_TO_DECRYPT.txt", "pay us");
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Ransom-note-like file name: {Path.GetFileName(note)} ("), "a ransom note warning");
    }

    // ---- canary files: the first run places them, and from then on any change to one of them is reported

    private string CanaryPath(string name = "Important-Notes.txt") => _temp.Combine($@"monitored\{name}");

    [Fact]
    public async Task CanaryOverwrittenWithRandomBytes_RaisesACanaryWarning_AndAnEntropyWarning()
    {
        _temp.CreateFile(@"monitored\report.txt", Document(5_000));
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();
        var canary = CanaryPath();
        Assert.True(File.Exists(canary), "the first run places the canary");

        await File.WriteAllBytesAsync(canary, System.Security.Cryptography.RandomNumberGenerator.GetBytes(CanaryContent.Bytes.Length));

        await Eventually.TrueAsync(() => _log.Contains($"Warning: Canary file: {Path.GetFileName(canary)} (modified)"), "a canary warning for the encrypted canary");
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Entropy increase: {Path.GetFileName(canary)} ("), "an entropy warning for the encrypted canary");
    }

    [Fact]
    public async Task DeletedCanary_RaisesACanaryWarning()
    {
        _temp.CreateDirectory("monitored");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();
        var canary = CanaryPath("Meeting-Notes.txt");

        File.Delete(canary);

        await Eventually.TrueAsync(() => _log.Contains($"Warning: Canary file: {Path.GetFileName(canary)} (deleted)"), "a canary warning for the deleted canary");
    }

    [Fact]
    public async Task RenamedCanary_RaisesACanaryWarning_AndASuffixWarning()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.Detection.SuspiciousSuffixes = [".locked"];
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();
        var canary = CanaryPath();
        var renamed = canary + ".locked";

        File.Move(canary, renamed);

        await Eventually.TrueAsync(() => _log.Contains($"Warning: Canary file: {Path.GetFileName(renamed)} (renamed)"), "a canary warning for the renamed canary");
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Suspicious suffix: {Path.GetFileName(renamed)} ("), "a suffix warning for the renamed canary");
    }

    [Fact]
    public async Task CanaryDeletedWhileFileGuardWasNotRunning_IsFoundByTheStartupScan()
    {
        _temp.CreateDirectory("monitored");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        var canary = CanaryPath();

        File.Delete(canary); // FileGuard is "off"
        await StartMonitoringAsync(startup);

        await Eventually.TrueAsync(() => _log.Contains($"Warning: Canary file: {Path.GetFileName(canary)} (deleted)"), "the startup scan to find the missing canary");
    }

    [Fact]
    public async Task RestoredCanary_IsNotReported_WhenFileGuardIsStartedAgain()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        var startup = await TakeBaselineAsync(settings);
        var canary = CanaryPath();
        var other = CanaryPath("Meeting-Notes.txt");
        await File.WriteAllBytesAsync(canary, System.Security.Cryptography.RandomNumberGenerator.GetBytes(3000));
        File.Delete(other);

        var restore = await _services!.GetRequiredService<StartupRunner>().RestoreCanariesAsync(new StringWriter(), CancellationToken.None);
        Assert.Equal(StartupRunner.Success, restore.ExitCode);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        Assert.False(_log.Contains("Canary file"), "a canary that matches its baseline again is not a change");
    }

    [Fact]
    public async Task OrdinaryEditToAFile_RaisesNoCanaryWarning_AndTheCanariesStayIntact()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", Document(5_000));
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        await File.WriteAllTextAsync(file, Document(5_500));
        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the edit to be reported");

        await Eventually.StaysFalseAsync(() => _log.Contains("Canary file"), TimeSpan.FromSeconds(1), "an ordinary edit is not a canary event");
        Assert.Equal(CanaryContent.Bytes.ToArray(), await File.ReadAllBytesAsync(CanaryPath()));
        Assert.Equal(CanaryContent.Bytes.ToArray(), await File.ReadAllBytesAsync(CanaryPath("Meeting-Notes.txt")));
    }

    [Fact]
    public async Task MonitoringItself_NeverWritesOrRecreatesACanary()
    {
        _temp.CreateDirectory("monitored");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();
        var canary = CanaryPath();

        File.Delete(canary);
        await Eventually.TrueAsync(() => _log.Contains($"Warning: Canary file: {Path.GetFileName(canary)} (deleted)"), "the deletion to be reported");

        await Eventually.StaysFalseAsync(() => File.Exists(canary), TimeSpan.FromSeconds(1.5), "FileGuard must not hide a deleted canary by re-creating it");
    }

    // ---- the risk score: the signals above are weighed together and the user is alerted

    [Fact]
    public async Task SixFilesEncryptedAndRenamed_RaiseAWarningAlert_ThatCountsEachFileOnce()
    {
        var originals = Enumerable.Range(1, 6).Select(n => _temp.CreateFile($@"monitored\budget{n}.txt", Document(20_000))).ToList();
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.Detection.SuspiciousSuffixes = [".locked"];
        settings.Reconciliation.MetadataScanInterval = TimeSpan.FromMinutes(30); // the watcher alone reports these changes, so a scan cannot split a rename
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        // What ransomware does to each file: encrypt the content, then rename it. Each step waits for its report.
        foreach (var original in originals)
        {
            await File.WriteAllBytesAsync(original, System.Security.Cryptography.RandomNumberGenerator.GetBytes(20_000));
            await Eventually.TrueAsync(() => _log.Contains($"Warning: Entropy increase: {Path.GetFileName(original)} ("), "an entropy warning for the encrypted file");

            var renamed = original + ".locked";
            File.Move(original, renamed);
            await Eventually.TrueAsync(() => _log.Contains($"Warning: Suspicious suffix: {Path.GetFileName(renamed)} ("), "a suffix warning for the renamed file");
        }

        await Eventually.TrueAsync(() => _alerts.Alerts.Any(a => a.Severity == Severity.Warning), "a Warning alert");
        var warning = _alerts.Alerts.First(a => a.Severity == Severity.Warning);
        // Entropy (5 files for its full 25 points) and suffix (3 files for its full 20) can earn 45 together, which is a Warning and never Critical.
        // Each file is listed once, under its latest name: a file that was encrypted and then renamed is one file, not two. Without the link
        // between the old and the new name, the two indicators would list different paths for the same files.
        var entropy = warning.Assessment.Indicators.Single(i => i.Type == IndicatorType.EntropyIncrease);
        var suffix = warning.Assessment.Indicators.Single(i => i.Type == IndicatorType.SuspiciousSuffix);
        var affected = warning.Assessment.AffectedFiles;
        Assert.Equal(affected.Count, affected.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(Math.Max(entropy.DistinctFiles, suffix.DistinctFiles), affected.Count);
        Assert.DoesNotContain(affected, path => affected.Contains(path + ".locked", StringComparer.OrdinalIgnoreCase));

        await Eventually.StaysFalseAsync(() => _alerts.Alerts.Any(a => a.Severity == Severity.Critical), TimeSpan.FromSeconds(1.5), "no Critical alert");
        Assert.Equal(Severity.Warning, _alerts.Alerts[^1].Severity);
    }

    [Fact]
    public async Task ADeletedCanary_RaisesAnInfoAlert_ThatNamesIt_AndTheAlertIsInTheLogFile()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();
        var canary = CanaryPath();

        File.Delete(canary);

        await Eventually.TrueAsync(() => _alerts.Alerts.Count == 1, "an alert for the deleted canary");
        var alert = _alerts.Alerts[0];
        Assert.Equal(Severity.Info, alert.Severity); // a canary alone earns its weight of 20 points, which is above Info (15) and below Warning (35)
        Assert.Equal(20, alert.Assessment.Score);
        Assert.Equal([canary], alert.Assessment.AffectedFiles);
        Assert.Contains(alert.Assessment.Indicators, i => i.Type == IndicatorType.Canary && i.Points == 20);

        var logFile = Path.Combine(settings.BaselineDirectory, "alerts.jsonl");
        await Eventually.TrueAsync(() => File.Exists(logFile) && File.ReadAllText(logFile).Contains(canary.Replace(@"\", @"\\")), "the alert in alerts.jsonl");
    }

    [Fact]
    public async Task ACanaryThatIsEncrypted_TogetherWithARateBurst_RaisesAWarningAlert()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.FileActivity.Rules = [new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 6 }];
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        await File.WriteAllBytesAsync(CanaryPath(), System.Security.Cryptography.RandomNumberGenerator.GetBytes(CanaryContent.Bytes.Length));
        for (var i = 0; i < 8; i++)
        {
            _temp.CreateFile($@"monitored\burst{i}.txt", $"file number {i}");
        }

        // Canary (20) and change rate (20) together are 40 points, which is a Warning.
        await Eventually.TrueAsync(() => _alerts.Alerts.Any(a => a.Severity >= Severity.Warning), "a Warning alert");
        var warning = _alerts.Alerts.First(a => a.Severity >= Severity.Warning);
        Assert.Contains(warning.Assessment.Indicators, i => i.Type == IndicatorType.Canary && i.Points > 0);
        Assert.Contains(warning.Assessment.Indicators, i => i.Type == IndicatorType.ChangeRate && i.Points > 0);
        Assert.True(warning.Assessment.Score >= 40);
    }

    [Fact]
    public async Task ABurstOfNewFilesAlone_RaisesOnlyAnInfoAlert()
    {
        _temp.CreateDirectory("monitored");
        var settings = SettingsFor(_temp.Combine("monitored"));
        settings.FileActivity.Rules = [new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 6 }];
        var startup = await TakeBaselineAsync(settings);
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        for (var i = 0; i < 8; i++)
        {
            _temp.CreateFile($@"monitored\burst{i}.txt", $"file number {i}");
        }

        await Eventually.TrueAsync(() => _alerts.Alerts.Count >= 1, "an alert for the burst");
        await Eventually.StaysFalseAsync(() => _alerts.Alerts.Any(a => a.Severity != Severity.Info), TimeSpan.FromSeconds(1.5), "a burst alone is only a notice");
        Assert.Contains(_alerts.Alerts[0].Assessment.Indicators, i => i.Type == IndicatorType.ChangeRate);
    }

    [Fact]
    public async Task OrdinaryEdits_RaiseNoAlert()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", Document(20_000));
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await WaitForStartupToSettleAsync();

        await File.WriteAllTextAsync(file, Document(20_500));
        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the edit to be reported");

        await Eventually.StaysFalseAsync(() => _alerts.Alerts.Count > 0, TimeSpan.FromSeconds(1.5), "an ordinary edit is not an incident");
    }

    [Fact]
    public async Task OrdinaryActivity_RaisesNoFileActivityWarning()
    {
        var file = _temp.CreateFile(@"monitored\report.txt", "original");
        var startup = await TakeBaselineAsync(SettingsFor(_temp.Combine("monitored")));
        await StartMonitoringAsync(startup);
        await Eventually.TrueAsync(() => _log.Contains("Scan finished"), "the startup scan to finish");

        await File.WriteAllTextAsync(file, "edited once");
        await Eventually.TrueAsync(() => _log.Contains($"Modified: {file}"), "the edit to be reported");

        Assert.False(_log.Contains("File activity:"), "one edited file is not abnormal activity");
    }
}
