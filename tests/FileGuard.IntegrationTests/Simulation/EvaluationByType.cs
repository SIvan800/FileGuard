using FileGuard.Simulator;
using Xunit.Abstractions;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The same attacks, run against ONE type of file at a time, so the effect of the type can be seen. Each run uses a sandbox of 400 files
/// (160 text files, 100 documents, 80 PDFs, 60 images) and attacks the first 60 files of the type, so every type gets the same number of
/// attacked files; with fewer than the 50 files of the shipped rate threshold, a type could never raise the rate indicator, and that would
/// be an effect of the number, not of the type. The type is the only thing that differs between the four test classes below.
/// Like all evaluation tests these only RECORD what FileGuard did, per type, and assert nothing about alerts, scores, severities or which
/// indicators appeared. In particular nothing says that the entropy indicator must work on a type: the table shows where it does and where it
/// cannot. The only things asserted are about the simulator (60 files really were hit).
/// </summary>
[Trait("Category", "Evaluation")]
public abstract class EvaluationByType(TestFileType type, ITestOutputHelper output) : IAsyncDisposable
{
    private const int SandboxFiles = 400;
    private const int Attacked = 60;

    private readonly ExperimentHost _host = new(output);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task EvaluateAsync(string scenario, ScenarioOptions options, int expectedFilesHit = Attacked)
    {
        var outcome = await _host.RunAsync(scenario, options with { Types = type, Files = options.Files ?? Attacked }, SandboxFiles);

        Assert.Equal(expectedFilesHit, outcome.FilesHit); // the simulator really attacked the files, all of the same type
        Assert.All(outcome.Actions, action => Assert.Equal(type, action.FileType));
    }

    [Fact]
    public Task Evaluate_FullEncryption() => EvaluateAsync("full-encryption", new ScenarioOptions { Delay = TimeSpan.Zero });

    [Fact]
    public Task Evaluate_FullEncryption_WithRenames() => EvaluateAsync("full-encryption", new ScenarioOptions { Delay = TimeSpan.Zero, Suffix = ".locked" });

    [Fact]
    public Task Evaluate_PartialEncryption_Of80Percent() => EvaluateAsync("partial-encryption", new ScenarioOptions { Delay = TimeSpan.Zero, Portion = 0.8 });

    [Fact]
    public Task Evaluate_HighRateModification() => EvaluateAsync("high-rate-modification", new ScenarioOptions { Delay = TimeSpan.Zero });

    [Fact]
    public Task Evaluate_RenameOnly() => EvaluateAsync("rename-only", new ScenarioOptions { Delay = TimeSpan.Zero });

    // The ordinary session limited to this type: for text and Word documents it is edits and saves, for PDFs and images only renames that keep the suffix.
    [Fact]
    public async Task Evaluate_LegitimateSession()
    {
        var outcome = await _host.RunAsync("legit-session", new ScenarioOptions { Delay = TimeSpan.FromMilliseconds(100), Types = type }, SandboxFiles);

        Assert.NotEmpty(outcome.Actions);
        Assert.All(outcome.Actions, action => Assert.Equal(type, action.FileType));
    }
}

public sealed class TextFilesEvaluation(ITestOutputHelper output) : EvaluationByType(TestFileType.Text, output);

public sealed class OfficeFilesEvaluation(ITestOutputHelper output) : EvaluationByType(TestFileType.Office, output);

public sealed class PdfFilesEvaluation(ITestOutputHelper output) : EvaluationByType(TestFileType.Pdf, output);

public sealed class ImageFilesEvaluation(ITestOutputHelper output) : EvaluationByType(TestFileType.Image, output);
