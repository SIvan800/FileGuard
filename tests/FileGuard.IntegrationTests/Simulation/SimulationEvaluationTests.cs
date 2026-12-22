using FileGuard.Simulator;
using Xunit.Abstractions;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The evaluation of FileGuard against the simulator's scenarios, on the test coverage mix (all four types together; not a picture of an average
/// computer). The real FileGuard, with the settings that ship, monitors a sandbox while the simulator acts out a scenario, and what FileGuard
/// reported is RECORDED: one line in the test output and one in simulation-results.csv.
/// These tests are measurements, not checks. They never assert a risk score, a severity or even that an alert was raised, because the weights and
/// thresholds are placeholders and because the aim is to learn what FileGuard does, not to make it pass. The only things asserted are about the
/// simulator: that the scenario really acted on files, so a row in the table is a real experiment. Whatever FileGuard did, the table shows it,
/// including the scenarios that get through and the legitimate ones that are mistaken for an attack.
/// </summary>
[Trait("Category", "Evaluation")]
public sealed class SimulationEvaluationTests(ITestOutputHelper output) : IAsyncDisposable
{
    private readonly ExperimentHost _host = new(output);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private static ScenarioOptions Fast() => new() { Delay = TimeSpan.Zero };

    private async Task EvaluateAsync(string scenario, ScenarioOptions options, Action<FileGuard.Core.Settings.FileGuardSettings>? configure = null)
    {
        var outcome = await _host.RunAsync(scenario, options, configure: configure);

        Assert.NotEmpty(outcome.Actions); // the scenario really did something to files
    }

    // ---- attacks

    [Fact]
    public Task Evaluate_HighRateModification() => EvaluateAsync("high-rate-modification", Fast());

    [Fact]
    public Task Evaluate_FullEncryption() => EvaluateAsync("full-encryption", Fast());

    [Fact]
    public Task Evaluate_FullEncryption_WithRenames() => EvaluateAsync("full-encryption", Fast() with { Suffix = ".locked" });

    [Fact]
    public Task Evaluate_FullEncryption_WithRenamesAndANote() => EvaluateAsync("full-encryption", Fast() with { Suffix = ".locked", DropNote = true });

    [Fact]
    public Task Evaluate_PartialEncryption_Of80Percent() => EvaluateAsync("partial-encryption", Fast() with { Portion = 0.8 });

    [Fact]
    public Task Evaluate_PartialEncryption_Of30Percent() => EvaluateAsync("partial-encryption", Fast() with { Portion = 0.3 });

    [Fact]
    public Task Evaluate_RenameOnly() => EvaluateAsync("rename-only", Fast());

    [Fact]
    public Task Evaluate_AttackOnTheCanaryFiles() => EvaluateAsync("full-encryption", Fast() with { Files = 3, HitCanaries = true });

    // Scaled down: a risk window of 2 s and a pause of 0.8 s between files stand for the 5-minute window and a pause of minutes.
    [Fact]
    public Task Evaluate_SlowEncryption_ScaledDown() => EvaluateAsync(
        "slow-encryption",
        new ScenarioOptions { Files = 8, Delay = TimeSpan.FromSeconds(0.8) },
        settings => settings.Risk.Window = TimeSpan.FromSeconds(2));

    // ---- ordinary user activity

    [Fact]
    public Task Evaluate_LegitimateSession() => EvaluateAsync("legit-session", new ScenarioOptions { Delay = TimeSpan.FromMilliseconds(100) });

    [Fact]
    public Task Evaluate_LegitimateCopyOfThirtyFiles() => EvaluateAsync("legit-copy", Fast() with { Files = 30 });

    [Fact]
    public Task Evaluate_LegitimateExtractionOfAnArchive() => EvaluateAsync("legit-extract", Fast());
}
