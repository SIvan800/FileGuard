using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using static FileGuard.UnitTests.Fakes.DetectionTestData;

namespace FileGuard.UnitTests.Detection;

/// <summary>
/// The risk formula, tested with hand-built signals: how many distinct files, how many points each type earns, and which severity the sum gets.
/// The settings are the shipped defaults: a weight of 20 for each of the five types of evidence, except that the gradual share is switched on
/// on purpose (entropy earns its full weight at 5 files and suffix at 3) so that this mechanism is tested; the defaults, where one file is
/// enough, have their own tests at the end. Thresholds of 15 (Info), 35 (Warning) and 60 (Critical).
/// </summary>
public class RiskScorerTests
{
    private readonly RiskSettings _settings = new();
    private readonly RiskScorer _scorer;

    public RiskScorerTests()
    {
        _settings.EntropyIncreaseFilesForFullWeight = 5;
        _settings.SuspiciousSuffixFilesForFullWeight = 3;
        _scorer = new RiskScorer(_settings);
    }

    private static DateTimeOffset At(int seconds) => Now.AddSeconds(seconds);

    private static string File(int number) => $@"C:\Docs\file{number}.docx";

    private static EntropyIncreaseSignal Entropy(string path, int seconds = 0, string? oldPath = null) =>
        new(path, At(seconds), 4.0, 7.9, oldPath);

    private static SuspiciousSuffixSignal Suffix(string path, int seconds = 0, string? oldPath = null) =>
        new(path, At(seconds), ".locked", ".docx", SuffixRules.OnSuspiciousList, oldPath);

    private static RansomNoteSignal Note(string path = @"C:\Docs\HOW_TO_DECRYPT.txt", int seconds = 0) =>
        new(path, At(seconds), "*HOW?TO?DECRYPT*");

    private static CanarySignal Canary(string path = @"C:\Docs\Important-Notes.txt", int seconds = 0) =>
        new(path, At(seconds), ChangeType.Modified, null);

    private static FileActivitySignal Rate(int files = 60, int seconds = 0, int threshold = 50) =>
        new(TimeSpan.FromSeconds(10), threshold, files, new Dictionary<FileSystemEventType, int>(), [], At(seconds));

    private RiskAssessment Assess(IEnumerable<DetectionSignal> files, params FileActivitySignal[] activity) =>
        _scorer.Assess(files, activity);

    private static IEnumerable<DetectionSignal> EntropyOn(int files, int firstNumber = 1) =>
        Enumerable.Range(firstNumber, files).Select(n => (DetectionSignal)Entropy(File(n)));

    private static IEnumerable<DetectionSignal> SuffixOn(int files, int firstNumber = 1) =>
        Enumerable.Range(firstNumber, files).Select(n => (DetectionSignal)Suffix(File(n) + ".locked"));

    private static int PointsOf(RiskAssessment assessment, IndicatorType type) =>
        assessment.Indicators.Single(i => i.Type == type).Points;

    // ---- nothing

    [Fact]
    public void NoSignals_GiveAnEmptyAssessment()
    {
        var assessment = Assess([]);

        Assert.Equal(RiskAssessment.Empty, assessment);
        Assert.Equal(0, assessment.Score);
        Assert.Null(assessment.Severity);
    }

    [Fact]
    public void OneFileWithAnEntropyIncrease_EarnsAShareOfThePoints_ButNoAlert()
    {
        var assessment = Assess([Entropy(File(1))]);

        Assert.Equal(4, assessment.Score); // 1 of 5 files: a fifth of 20
        Assert.Null(assessment.Severity);
        var indicator = Assert.Single(assessment.Indicators);
        Assert.Equal(new IndicatorEvidence(IndicatorType.EntropyIncrease, 1, 4, 20, "Entropy increase on 1 file"), indicator);
        Assert.Equal([File(1)], assessment.AffectedFiles);
    }

    // ---- points per type

    [Theory]
    [InlineData(1, 4)]
    [InlineData(2, 8)]
    [InlineData(3, 12)]
    [InlineData(4, 16)]
    [InlineData(5, 20)]
    [InlineData(6, 20)] // more files than needed add nothing
    [InlineData(500, 20)]
    public void EntropyPointsGrowWithTheNumberOfFiles_UpToTheFullWeight(int files, int points)
    {
        Assert.Equal(points, PointsOf(Assess(EntropyOn(files)), IndicatorType.EntropyIncrease));
    }

    [Theory]
    [InlineData(1, 7)] // 20 / 3 = 6.67, rounded
    [InlineData(2, 13)] // 13.33
    [InlineData(3, 20)]
    [InlineData(10, 20)]
    public void SuffixPointsGrowWithTheNumberOfFiles_UpToTheFullWeight(int files, int points)
    {
        Assert.Equal(points, PointsOf(Assess(SuffixOn(files)), IndicatorType.SuspiciousSuffix));
    }

    [Fact]
    public void ARansomNoteName_EarnsItsWholeWeight_FromOneFile()
    {
        var assessment = Assess([Note()]);

        Assert.Equal(20, assessment.Score);
        Assert.Equal(Severity.Info, assessment.Severity);
        Assert.Equal("Ransom-note-like file name: 1 file", Assert.Single(assessment.Indicators).Description);
    }

    [Fact]
    public void ACanary_EarnsItsWholeWeight_FromOneFile_AndHasNoSpecialRuleYet()
    {
        var assessment = Assess([Canary()]);

        Assert.Equal(20, assessment.Score);
        Assert.Equal(Severity.Info, assessment.Severity); // like any other single type
        Assert.Equal("Canary file touched: 1 file", Assert.Single(assessment.Indicators).Description);
        Assert.Equal(20, Assert.Single(assessment.Indicators).MaxPoints);
    }

    [Fact]
    public void ARateSignal_EarnsItsWholeWeight_AndAddsNoFilesToTheAffectedList()
    {
        var assessment = Assess([], Rate(files: 412, threshold: 50));

        Assert.Equal(20, assessment.Score);
        Assert.Equal(Severity.Info, assessment.Severity); // a ZIP extraction alone is only a notice
        Assert.Equal("Change rate: 412 files in 10 s (limit 50)", Assert.Single(assessment.Indicators).Description);
        Assert.Empty(assessment.AffectedFiles);
    }

    // ---- the sum and the severities

    [Fact]
    public void ThePointsOfAllTypesAreAdded()
    {
        var assessment = Assess([.. EntropyOn(5), .. SuffixOn(3, firstNumber: 10)], Rate());

        Assert.Equal(20 + 20 + 20, assessment.Score);
        Assert.Equal(Severity.Critical, assessment.Severity);
    }

    [Fact]
    public void WeakEvidenceOfSeveralTypes_AddsUp()
    {
        // Two files with a higher entropy (8 points) and one file with a suspicious suffix (7 points): none alone is enough, together they are.
        var assessment = Assess([.. EntropyOn(2), Suffix(@"C:\Docs\x.locked")]);

        Assert.Equal(15, assessment.Score);
        Assert.Equal(Severity.Info, assessment.Severity);
    }

    [Fact]
    public void AllFiveTypes_AddUpToTheMaximum()
    {
        var assessment = Assess([.. EntropyOn(5), .. SuffixOn(3, firstNumber: 10), Note(), Canary()], Rate());

        Assert.Equal(100, assessment.Score);
        Assert.Equal(Severity.Critical, assessment.Severity);
        Assert.Equal(5, assessment.Indicators.Count);
    }

    [Fact]
    public void TheScoreNeverExceeds100_EvenWhenTheWeightsAddUpToMore()
    {
        _settings.Weights.ChangeRate = 100;
        _settings.Weights.Canary = 100;

        Assert.Equal(100, Assess([Canary()], Rate()).Score);
    }

    [Theory]
    [InlineData(3, 12, null)] // below Info
    [InlineData(4, 16, Severity.Info)]
    [InlineData(5, 20, Severity.Info)]
    public void EntropyAlone_ReachesInfoAtTheThreshold(int files, int score, Severity? severity)
    {
        var assessment = Assess(EntropyOn(files));

        Assert.Equal(score, assessment.Score);
        Assert.Equal(severity, assessment.Severity);
    }

    [Fact]
    public void TheSeverityChangesExactlyAtTheThresholds()
    {
        // 20 (entropy, 5 files) + suffix on 1, 2 and 3 files (7, 13, 20 points) and a ransom note (20).
        var entropy = EntropyOn(5).ToList();

        Assert.Equal((27, Severity.Info), Outcome([.. entropy, .. SuffixOn(1, firstNumber: 20)]));
        Assert.Equal((33, Severity.Info), Outcome([.. entropy, .. SuffixOn(2, firstNumber: 20)]));
        Assert.Equal((40, Severity.Warning), Outcome([.. entropy, .. SuffixOn(3, firstNumber: 20)]));
        Assert.Equal((60, Severity.Critical), Outcome([.. entropy, .. SuffixOn(3, firstNumber: 20), Note()])); // exactly the Critical threshold
        Assert.Equal((35, Severity.Warning), Outcome([.. EntropyOn(2), .. SuffixOn(1, firstNumber: 20), Canary()])); // exactly the Warning threshold: 8 + 7 + 20
        Assert.Equal((28, Severity.Info), Outcome([.. EntropyOn(2), Canary()])); // 8 + 20
    }

    private (int, Severity?) Outcome(IEnumerable<DetectionSignal> signals)
    {
        var assessment = Assess(signals);
        return (assessment.Score, assessment.Severity);
    }

    [Fact]
    public void ScoreAndSeverityComeFromTheSettings()
    {
        _settings.Weights.Canary = 70;
        _settings.Thresholds.Critical = 70;

        var assessment = Assess([Canary()]);

        Assert.Equal(70, assessment.Score);
        Assert.Equal(Severity.Critical, assessment.Severity);
    }

    [Fact]
    public void TheFilesNeededForFullWeightComeFromTheSettings()
    {
        _settings.EntropyIncreaseFilesForFullWeight = 2;
        _settings.SuspiciousSuffixFilesForFullWeight = 1;

        var assessment = Assess([Entropy(File(1)), Suffix(@"C:\Docs\x.locked")]);

        Assert.Equal(10, PointsOf(assessment, IndicatorType.EntropyIncrease)); // half of 20
        Assert.Equal(20, PointsOf(assessment, IndicatorType.SuspiciousSuffix));
    }

    // ---- distinct files

    [Fact]
    public void ManySignalsOnOneFile_AreOneFile()
    {
        var assessment = Assess(Enumerable.Range(0, 50).Select(i => (DetectionSignal)Entropy(File(1), seconds: i)));

        Assert.Equal(1, Assert.Single(assessment.Indicators).DistinctFiles);
        Assert.Equal(4, assessment.Score);
        Assert.Equal([File(1)], assessment.AffectedFiles);
    }

    [Fact]
    public void AFileThatIsEncryptedAndRenamed_IsCountedOnce()
    {
        // Three files, each with an entropy signal and a suffix signal for its new name. Without the link between the names it would be six files.
        var signals = new List<DetectionSignal>();
        for (var n = 1; n <= 3; n++)
        {
            signals.Add(Entropy(File(n), seconds: 1));
            signals.Add(Suffix(File(n) + ".locked", seconds: 2, oldPath: File(n)));
        }

        var assessment = Assess(signals);

        Assert.Equal(3, assessment.AffectedFiles.Count);
        Assert.All(assessment.AffectedFiles, path => Assert.EndsWith(".locked", path)); // shown under the latest name
        Assert.Equal(3, assessment.Indicators.Single(i => i.Type == IndicatorType.EntropyIncrease).DistinctFiles);
        Assert.Equal(3, assessment.Indicators.Single(i => i.Type == IndicatorType.SuspiciousSuffix).DistinctFiles);
        Assert.Equal(12 + 20, assessment.Score); // 3 of 5 entropy files, 3 of 3 suffix files
    }

    [Fact]
    public void ARenameThatCarriesTheOldPathOnItsOwnSignal_IsTheSameFileAsTheEarlierSignal()
    {
        var assessment = Assess([Entropy(File(1), seconds: 1), Entropy(File(1) + ".locked", seconds: 2, oldPath: File(1))]);

        Assert.Equal(1, Assert.Single(assessment.Indicators).DistinctFiles);
        Assert.Equal(4, assessment.Score);
    }

    [Fact]
    public void SeveralRenamesInARow_AreStillOneFile()
    {
        var assessment = Assess([Suffix(@"C:\Docs\b.locked", 1, oldPath: @"C:\Docs\a.docx"), Suffix(@"C:\Docs\c.locked", 2, oldPath: @"C:\Docs\b.locked")]);

        Assert.Equal([@"C:\Docs\c.locked"], assessment.AffectedFiles);
        Assert.Equal(1, Assert.Single(assessment.Indicators).DistinctFiles);
    }

    [Fact]
    public void PathsDifferingOnlyInCase_AreOneFile()
    {
        var assessment = Assess([Entropy(@"C:\Docs\Report.docx"), Entropy(@"c:\docs\REPORT.DOCX")]);

        Assert.Equal(1, Assert.Single(assessment.Indicators).DistinctFiles);
    }

    [Fact]
    public void TheSameFileInTwoTypes_IsOneAffectedFile_ButEarnsPointsInBoth()
    {
        var assessment = Assess([Entropy(File(1)), Note(File(1))]);

        Assert.Single(assessment.AffectedFiles);
        Assert.Equal(4 + 20, assessment.Score);
    }

    [Fact]
    public void AffectedFiles_AreSortedByPath_AndNeverContainDuplicates()
    {
        var assessment = Assess([Entropy(@"C:\Docs\b.docx"), Entropy(@"C:\Docs\a.docx"), Canary(@"C:\Docs\Important-Notes.txt"), Entropy(@"C:\Docs\A.docx")]);

        Assert.Equal([@"C:\Docs\A.docx", @"C:\Docs\b.docx", @"C:\Docs\Important-Notes.txt"], assessment.AffectedFiles);
    }

    // ---- structure of the result

    [Fact]
    public void Indicators_AreListedByPoints_TheMostFirst()
    {
        var assessment = Assess([Entropy(File(1)), Note()], Rate());

        Assert.Equal([IndicatorType.ChangeRate, IndicatorType.RansomNote, IndicatorType.EntropyIncrease], assessment.Indicators.Select(i => i.Type));
        Assert.Equal([20, 20, 4], assessment.Indicators.Select(i => i.Points)); // equal points: ordered by type
    }

    [Fact]
    public void WhenSeveralRateSignalsExist_TheLatestIsDescribed()
    {
        var assessment = Assess([], Rate(files: 60, seconds: 1), Rate(files: 300, seconds: 5), Rate(files: 90, seconds: 3));

        Assert.Equal(300, Assert.Single(assessment.Indicators).DistinctFiles);
        Assert.Equal(20, assessment.Score); // still one rate indicator, not three
    }

    [Fact]
    public void ASignalOfAnUnknownType_IsIgnored()
    {
        var assessment = Assess([new UnknownSignal(File(1), At(0))]);

        Assert.Equal(RiskAssessment.Empty, assessment);
    }

    [Fact]
    public void TheSameSignals_AlwaysGiveTheSameAssessment()
    {
        DetectionSignal[] signals = [.. EntropyOn(6), .. SuffixOn(4, firstNumber: 7)];

        var first = Assess(signals);
        var second = Assess(signals);

        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Severity, second.Severity);
        Assert.Equal(first.AffectedFiles, second.AffectedFiles);
        Assert.Equal(first.Indicators, second.Indicators);
    }

    // ---- the shipped defaults: every type of evidence earns its whole weight, even on a single file

    [Fact]
    public void ByDefault_AnEntropyIncreaseOnASingleFile_EarnsTheWholeWeight()
    {
        var assessment = new RiskScorer(new RiskSettings()).Assess([Entropy(File(1))], []);

        Assert.Equal(20, assessment.Score);
        Assert.Equal(Severity.Info, assessment.Severity);
        Assert.Equal(new IndicatorEvidence(IndicatorType.EntropyIncrease, 1, 20, 20, "Entropy increase on 1 file"), Assert.Single(assessment.Indicators));
    }

    [Fact]
    public void ByDefault_ASuspiciousSuffixOnASingleFile_EarnsTheWholeWeight_AndMoreFilesAddNothing()
    {
        var scorer = new RiskScorer(new RiskSettings());

        Assert.Equal(20, scorer.Assess([Suffix(@"C:\Docs\a.locked")], []).Score);
        Assert.Equal(20, scorer.Assess([.. SuffixOn(10)], []).Score);
    }

    [Fact]
    public void ByDefault_EachTypeEarns20_SoTheSeverityCountsTheTypes()
    {
        var scorer = new RiskScorer(new RiskSettings());
        DetectionSignal entropy = Entropy(File(1));
        DetectionSignal suffix = Suffix(@"C:\Docs\a.locked");

        Assert.Equal((20, Severity.Info), Pair(scorer.Assess([entropy], [])));
        Assert.Equal((40, Severity.Warning), Pair(scorer.Assess([entropy, suffix], [])));
        Assert.Equal((60, Severity.Critical), Pair(scorer.Assess([entropy, suffix, Note()], [])));
        Assert.Equal((100, Severity.Critical), Pair(scorer.Assess([entropy, suffix, Note(), Canary()], [Rate()])));
    }

    private static (int, Severity?) Pair(RiskAssessment assessment) => (assessment.Score, assessment.Severity);

    private sealed record UnknownSignal(string Path, DateTimeOffset DetectedAt) : DetectionSignal(Path, DetectedAt);
}
