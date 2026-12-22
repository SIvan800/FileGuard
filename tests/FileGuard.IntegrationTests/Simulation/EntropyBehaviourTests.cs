using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using FileGuard.IntegrationTests.Support;
using FileGuard.Simulator;
using Xunit.Abstractions;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// Entropy under controlled conditions, in two separate steps that are never mixed up.
/// The first step is about the FILES: when the simulator "encrypts" a file, how much does its entropy rise, for each type? This is a measurement
/// of the experiment's inputs and says nothing about FileGuard. The second step is about the DETECTOR: given exactly those before-and-after
/// files, does EntropyIncreaseDetector do what its rule says (report a rise of at least the configured minimum, in files of at least the
/// configured size)? The expected answer is calculated from the rule and the measured entropy, and is never written down as "must be detected",
/// so these tests cannot force FileGuard to detect something. What a detector cannot see (a compressed file that was already almost random)
/// shows up as a measured fact and a "not reported" answer, which the evaluation of the whole pipeline then records.
/// </summary>
public sealed class EntropyBehaviourTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly EntropyIncreaseSettings _rule = new DetectionSettings().EntropyIncrease;

    public void Dispose() => _temp.Dispose();

    private static string RelativeTypeName(string path) => Path.GetExtension(path).ToLowerInvariant();

    private static FileChange Modified(string path, byte[] before, byte[] after) => new(
        ChangeType.Modified,
        path,
        null,
        DateTimeOffset.UtcNow,
        new FileFingerprint("current", after.Length, SimulationSupport.Entropy(after)),
        new BaselineEntry(path, Path.GetExtension(path), before.Length, DateTime.UtcNow, FileReadStatus.Success, "baseline", SimulationSupport.Entropy(before)));

    // The files of one type before and after the simulator attacked them.
    private async Task<List<(string Path, byte[] Before, byte[] After)>> AttackAsync(TestFileType type, ScenarioOptions? options = null, string scenario = "full-encryption")
    {
        var sandbox = SimulationSupport.NewSandbox(_temp, files: 60);
        var before = SimulationSupport.Snapshot(sandbox);

        await SimulationSupport.RunAsync(sandbox, scenario, (options ?? SimulationSupport.NoDelay()) with { Types = type, Files = 5 });

        var after = SimulationSupport.Snapshot(sandbox);
        return [.. before.Where(f => !f.Value.SequenceEqual(after[f.Key])).Select(f => (f.Key, f.Value, after[f.Key]))];
    }

    [Theory]
    [InlineData(TestFileType.Text)]
    [InlineData(TestFileType.Office)]
    [InlineData(TestFileType.Pdf)]
    [InlineData(TestFileType.Image)]
    public async Task Step1_AnEncryptedFile_EndsAtAboutEightBits_WhateverItsTypeWas(TestFileType type)
    {
        var files = await AttackAsync(type);

        Assert.Equal(5, files.Count);
        foreach (var (path, before, after) in files)
        {
            var (entropyBefore, entropyAfter) = (SimulationSupport.Entropy(before), SimulationSupport.Entropy(after));
            output.WriteLine($"{type,-6} {Path.GetFileName(path),-20} {entropyBefore:0.00} -> {entropyAfter:0.00}  (+{entropyAfter - entropyBefore:0.00})");

            Assert.True(entropyAfter > 7.9, $"{path}: {entropyAfter:0.00}");
            Assert.True(entropyAfter > entropyBefore);
        }
    }

    // The room a file has to rise is what is left under 8 bits. This is a fact about the inputs: text starts near 4 bits and has about 4 bits of
    // room, the compressed types start near 7.7 to 7.9 and have almost none.
    [Theory]
    [InlineData(TestFileType.Text, true)]
    [InlineData(TestFileType.Office, false)]
    [InlineData(TestFileType.Pdf, false)]
    [InlineData(TestFileType.Image, false)]
    public async Task Step1_OnlyTextHasEnoughRoomToRiseByTheMinimumIncrease(TestFileType type, bool hasRoom)
    {
        var files = await AttackAsync(type);

        Assert.All(files, file =>
        {
            var rise = SimulationSupport.Entropy(file.After) - SimulationSupport.Entropy(file.Before);
            Assert.Equal(hasRoom, rise >= _rule.MinimumIncrease);
        });
    }

    [Theory]
    [InlineData(TestFileType.Text)]
    [InlineData(TestFileType.Office)]
    [InlineData(TestFileType.Pdf)]
    [InlineData(TestFileType.Image)]
    public async Task Step2_TheDetectorAppliesItsRule_ToTheEncryptedFilesOfEveryType(TestFileType type)
    {
        var detector = new EntropyIncreaseDetector(new DetectionSettings());
        var files = await AttackAsync(type);

        foreach (var (path, before, after) in files)
        {
            var signals = detector.Inspect(Modified(path, before, after));
            var rise = SimulationSupport.Entropy(after) - SimulationSupport.Entropy(before);
            var largeEnough = before.Length >= _rule.MinimumFileSizeBytes && after.Length >= _rule.MinimumFileSizeBytes;

            output.WriteLine($"{type,-6} {Path.GetFileName(path),-20} rise {rise:0.00} (minimum {_rule.MinimumIncrease:0.0}): {(signals.Count == 1 ? "reported" : "not reported")}");

            // The expected answer is calculated from the rule, not chosen.
            Assert.Equal(largeEnough && rise >= _rule.MinimumIncrease, signals.Count == 1);

            if (signals.Count == 1)
            {
                var signal = Assert.IsType<EntropyIncreaseSignal>(signals[0]);
                Assert.Equal(SimulationSupport.Entropy(before), signal.BaselineEntropy, 6);
                Assert.Equal(SimulationSupport.Entropy(after), signal.CurrentEntropy, 6);
            }
        }
    }

    // A partly encrypted text file: the rise grows with the share that was overwritten, and the detector reports it from the share at which the
    // rise reaches the minimum. The share itself is printed so that the placeholder minimum can be judged against it.
    [Fact]
    public async Task Step1And2_PartialEncryptionOfText_RaisesTheEntropyInProportion_AndTheDetectorFollowsItsRule()
    {
        var detector = new EntropyIncreaseDetector(new DetectionSettings());
        var rises = new List<double>();

        foreach (var portion in new[] { 0.1, 0.3, 0.5, 0.7, 0.9, 1.0 })
        {
            using var temp = new TempDirectory();
            var sandbox = SimulationSupport.NewSandbox(temp, files: 20);
            var before = SimulationSupport.Snapshot(sandbox);
            await SimulationSupport.RunAsync(
                sandbox, "partial-encryption", SimulationSupport.NoDelay() with { Types = TestFileType.Text, Files = 3, Portion = portion, Mode = PartialMode.Intermittent });
            var after = SimulationSupport.Snapshot(sandbox);

            var changed = before.Where(f => !f.Value.SequenceEqual(after[f.Key])).ToList();
            Assert.Equal(3, changed.Count);

            var rise = changed.Average(f => SimulationSupport.Entropy(after[f.Key]) - SimulationSupport.Entropy(f.Value));
            var reported = changed.Count(f => detector.Inspect(Modified(f.Key, f.Value, after[f.Key])).Count == 1);
            rises.Add(rise);

            output.WriteLine($"portion {portion:0.0}: entropy rise {rise:0.00} bits, reported for {reported} of 3 files (minimum {_rule.MinimumIncrease:0.0})");
            Assert.Equal(changed.Count(f => SimulationSupport.Entropy(after[f.Key]) - SimulationSupport.Entropy(f.Value) >= _rule.MinimumIncrease), reported);
        }

        Assert.Equal(rises.Order(), rises); // more of the file overwritten, more entropy
    }

    [Fact]
    public async Task Step2_AFileThatWasRenamedAndEncrypted_IsComparedWithItsOwnPast_ByTheDetector()
    {
        var detector = new EntropyIncreaseDetector(new DetectionSettings());
        var files = await AttackAsync(TestFileType.Text);
        var (path, before, after) = files[0];

        var change = new FileChange(
            ChangeType.Renamed, path + ".locked", path, DateTimeOffset.UtcNow,
            new FileFingerprint("current", after.Length, SimulationSupport.Entropy(after)),
            Modified(path, before, after).Baseline);

        var signal = Assert.IsType<EntropyIncreaseSignal>(Assert.Single(detector.Inspect(change)));
        Assert.Equal(path, signal.OldPath);
        Assert.Equal(path + ".locked", signal.Path);
    }
}
