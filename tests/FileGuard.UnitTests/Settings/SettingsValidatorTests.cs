using FileGuard.Core.Settings;

namespace FileGuard.UnitTests.Settings;

public class SettingsValidatorTests
{
    private const string DefaultBaselineDirectory = @"C:\FileGuardBaseline";

    private static FileGuardSettings SettingsWithBaselineDirectory(string baselineDirectory, params string[] directories) =>
        new() { MonitoredDirectories = [.. directories], BaselineDirectory = baselineDirectory };

    private static FileGuardSettings Settings(params string[] directories) =>
        SettingsWithBaselineDirectory(DefaultBaselineDirectory, directories);

    private static FileGuardSettings WithDetection(Action<DetectionSettings> configure)
    {
        var settings = Settings(@"C:\Test");
        configure(settings.Detection);
        return settings;
    }

    [Fact]
    public void ShippedDetectionDefaults_AreValid_AndTheListsAreEmpty()
    {
        var settings = Settings(@"C:\Test");

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Empty(settings.Detection.SuspiciousSuffixes);
        Assert.Empty(settings.Detection.RansomNotePatterns);
        Assert.Equal(2.0, settings.Detection.EntropyIncrease.MinimumIncrease);
        Assert.Equal(1024, settings.Detection.EntropyIncrease.MinimumFileSizeBytes);
    }

    [Fact]
    public void WellFormedSuffixesAndPatterns_AreValid()
    {
        var settings = WithDetection(d =>
        {
            d.SuspiciousSuffixes = [".abc", ".WNCRY", ".a1"];
            d.RansomNotePatterns = ["*HOW?TO?DECRYPT*", "readme.txt"];
        });

        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(8.5)]
    [InlineData(double.NaN)]
    public void EntropyIncreaseOutsideItsScale_IsAnError(double increase)
    {
        var settings = WithDetection(d => d.EntropyIncrease.MinimumIncrease = increase);

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("Detection:EntropyIncrease:MinimumIncrease", error);
    }

    [Theory]
    [InlineData(8.0)]
    [InlineData(0.01)]
    public void EntropyIncreaseAtTheEdgesOfItsScale_IsValid(double increase)
    {
        Assert.Empty(SettingsValidator.Validate(WithDetection(d => d.EntropyIncrease.MinimumIncrease = increase)));
    }

    [Fact]
    public void MinimumFileSizeBelowOne_IsAnError()
    {
        var error = Assert.Single(SettingsValidator.Validate(WithDetection(d => d.EntropyIncrease.MinimumFileSizeBytes = 0)));

        Assert.Contains("Detection:EntropyIncrease:MinimumFileSizeBytes", error);
    }

    [Theory]
    [InlineData("locked")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".lo cked")]
    [InlineData(".*")]
    [InlineData(".a\\b")]
    [InlineData("*.locked")]
    public void MalformedSuffix_IsAnError(string suffix)
    {
        var error = Assert.Single(SettingsValidator.Validate(WithDetection(d => d.SuspiciousSuffixes = [".good", suffix])));

        Assert.Contains("Detection:SuspiciousSuffixes[1]", error);
    }

    [Fact]
    public void BlankRansomNotePattern_IsAnError()
    {
        var error = Assert.Single(SettingsValidator.Validate(WithDetection(d => d.RansomNotePatterns = ["*DECRYPT*", " "])));

        Assert.Contains("Detection:RansomNotePatterns[1]", error);
    }

    [Fact]
    public void OneValidDirectory_HasNoErrors()
    {
        Assert.Empty(SettingsValidator.Validate(Settings(@"C:\Test")));
    }

    [Fact]
    public void FiveValidDirectories_HaveNoErrors()
    {
        var settings = Settings(@"C:\A", @"C:\B", @"C:\C", @"D:\D", @"E:\E");

        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Fact]
    public void NoDirectories_IsAnError()
    {
        var errors = SettingsValidator.Validate(Settings());

        var error = Assert.Single(errors);
        Assert.Contains("No monitored directories", error);
    }

    [Fact]
    public void SixDirectories_IsAnError()
    {
        var errors = SettingsValidator.Validate(Settings(@"C:\A", @"C:\B", @"C:\C", @"C:\D", @"C:\E", @"C:\F"));

        var error = Assert.Single(errors);
        Assert.Contains("At most 5", error);
    }

    [Fact]
    public void BlankDirectory_IsAnError()
    {
        var errors = SettingsValidator.Validate(Settings(@"C:\A", "  "));

        var error = Assert.Single(errors);
        Assert.Contains("MonitoredDirectories[1] is empty", error);
    }

    [Theory]
    [InlineData(@"Documents")]
    [InlineData(@"..\Documents")]
    [InlineData(@"\Documents")]
    public void RelativePath_IsAnError(string directory)
    {
        var errors = SettingsValidator.Validate(Settings(directory));

        var error = Assert.Single(errors);
        Assert.Contains("not a full path", error);
        Assert.Contains(directory, error);
    }

    [Theory]
    [InlineData(@"C:\Test", @"C:\Test")]
    [InlineData(@"C:\Test", @"c:\TEST\")]
    [InlineData(@"C:\Test", @"C:\Other\..\Test")]
    public void SameDirectoryTwice_IsAnError(string first, string second)
    {
        var errors = SettingsValidator.Validate(Settings(first, second));

        var error = Assert.Single(errors);
        Assert.Contains("listed more than once", error);
    }

    [Fact]
    public void DirectoryInsideAnother_IsAnError()
    {
        var errors = SettingsValidator.Validate(Settings(@"C:\Test", @"C:\Test\Sub"));

        var error = Assert.Single(errors);
        Assert.Contains(@"'C:\Test\Sub' is inside 'C:\Test'", error);
    }

    [Fact]
    public void DirectoryInsideAnother_IsAnError_WhenListedInnerFirst()
    {
        var errors = SettingsValidator.Validate(Settings(@"C:\Test\Sub", @"C:\Test"));

        var error = Assert.Single(errors);
        Assert.Contains(@"'C:\Test\Sub' is inside 'C:\Test'", error);
    }

    [Fact]
    public void DirectoriesWithSimilarNames_AreNotNested()
    {
        Assert.Empty(SettingsValidator.Validate(Settings(@"C:\Data", @"C:\Data2")));
    }

    [Fact]
    public void BlankBaselineDirectory_IsAnError()
    {
        var errors = SettingsValidator.Validate(SettingsWithBaselineDirectory("", @"C:\Test"));

        var error = Assert.Single(errors);
        Assert.Contains("BaselineDirectory is empty", error);
    }

    [Fact]
    public void RelativeBaselineDirectory_IsAnError()
    {
        var errors = SettingsValidator.Validate(SettingsWithBaselineDirectory(@"baseline", @"C:\Test"));

        var error = Assert.Single(errors);
        Assert.Contains("BaselineDirectory 'baseline' is not a full path", error);
    }

    [Theory]
    [InlineData(@"C:\Test")]
    [InlineData(@"c:\test\")]
    [InlineData(@"C:\Test\Baseline")]
    public void BaselineDirectoryEqualToOrInsideAMonitoredDirectory_IsAnError(string baselineDirectory)
    {
        var errors = SettingsValidator.Validate(SettingsWithBaselineDirectory(baselineDirectory, @"C:\Test"));

        var error = Assert.Single(errors);
        Assert.Contains("must not be the monitored directory", error);
    }

    [Fact]
    public void BaselineDirectoryNextToAMonitoredDirectory_IsValid()
    {
        Assert.Empty(SettingsValidator.Validate(SettingsWithBaselineDirectory(@"C:\Test2", @"C:\Test")));
    }

    [Fact]
    public void SeveralProblems_AreAllReported()
    {
        var settings = Settings(@"", @"Documents", @"C:\Test", @"C:\Test\Sub");

        var errors = SettingsValidator.Validate(settings);

        Assert.Equal(3, errors.Count);
        Assert.Contains(errors, e => e.Contains("is empty"));
        Assert.Contains(errors, e => e.Contains("not a full path"));
        Assert.Contains(errors, e => e.Contains("is inside"));
    }

    [Fact]
    public void DefaultTimings_AreValid()
    {
        Assert.Empty(SettingsValidator.Validate(Settings(@"C:\Test")));
    }

    [Fact]
    public void QueueCapacityOfZero_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.Pipeline.RawEventQueueCapacity = 0;

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("RawEventQueueCapacity", error);
    }

    [Fact]
    public void ZeroReadAttempts_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.Pipeline.MaxReadAttempts = 0;

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("MaxReadAttempts", error);
    }

    [Fact]
    public void NonPositiveDurations_AreErrors()
    {
        var settings = Settings(@"C:\Test");
        settings.Pipeline.RetryDelay = TimeSpan.Zero;
        settings.Pipeline.WatcherRestartDelay = TimeSpan.FromSeconds(-1);
        settings.Reconciliation.MetadataScanInterval = TimeSpan.Zero;
        settings.Reconciliation.MinimumGapBetweenScans = TimeSpan.Zero;

        var errors = SettingsValidator.Validate(settings);

        Assert.Contains(errors, e => e.Contains("Pipeline:RetryDelay"));
        Assert.Contains(errors, e => e.Contains("Pipeline:WatcherRestartDelay"));
        Assert.Contains(errors, e => e.Contains("Reconciliation:MetadataScanInterval"));
        Assert.Contains(errors, e => e.Contains("Reconciliation:MinimumGapBetweenScans"));
    }

    [Fact]
    public void MaxRetryDelayShorterThanTheFirstDelay_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.Pipeline.RetryDelay = TimeSpan.FromSeconds(10);
        settings.Pipeline.MaxRetryDelay = TimeSpan.FromSeconds(5);

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("MaxRetryDelay", error);
    }

    [Fact]
    public void FullRehashMoreFrequentThanTheCheapScan_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.Reconciliation.MetadataScanInterval = TimeSpan.FromMinutes(10);
        settings.Reconciliation.FullRehashInterval = TimeSpan.FromMinutes(5);

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("FullRehashInterval", error);
    }

    [Fact]
    public void DefaultFileActivityRules_AreValid_AndAreTwoWindows()
    {
        var settings = Settings(@"C:\Test");

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Equal(2, settings.FileActivity.EffectiveRules.Count);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.FileActivity.EffectiveRules[0].Window);
        Assert.Equal(TimeSpan.FromMinutes(5), settings.FileActivity.EffectiveRules[1].Window);
    }

    [Fact]
    public void NoFileActivityRules_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.FileActivity.Rules = [];

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("FileActivity:Rules", error);
    }

    [Fact]
    public void FileActivityRuleWithoutALengthOrALimit_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.FileActivity.Rules =
        [
            new FileActivityRule { Window = TimeSpan.Zero, Threshold = 10 },
            new FileActivityRule { Window = TimeSpan.FromSeconds(10), Threshold = 0 },
        ];

        var errors = SettingsValidator.Validate(settings);

        Assert.Contains(errors, e => e.Contains("Rules[0]:Window"));
        Assert.Contains(errors, e => e.Contains("Rules[1]:Threshold"));
    }

    [Fact]
    public void DefaultRiskSettings_AreValid_AndArePlaceholders()
    {
        var settings = Settings(@"C:\Test");

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Equal(TimeSpan.FromMinutes(5), settings.Risk.Window);
        Assert.Equal(20, settings.Risk.Weights.ChangeRate);
        Assert.Equal(20, settings.Risk.Weights.EntropyIncrease);
        Assert.Equal(20, settings.Risk.Weights.SuspiciousSuffix);
        Assert.Equal(20, settings.Risk.Weights.RansomNote);
        Assert.Equal(20, settings.Risk.Weights.Canary);
        Assert.Equal(1, settings.Risk.EntropyIncreaseFilesForFullWeight);
        Assert.Equal(1, settings.Risk.SuspiciousSuffixFilesForFullWeight);
        Assert.Equal((15, 35, 60), (settings.Risk.Thresholds.Info, settings.Risk.Thresholds.Warning, settings.Risk.Thresholds.Critical));
        Assert.Equal(10, settings.Risk.ConsoleFilesShown);
    }

    [Theory]
    [InlineData("Risk:Window")]
    [InlineData("Risk:EntropyIncreaseFilesForFullWeight")]
    [InlineData("Risk:SuspiciousSuffixFilesForFullWeight")]
    [InlineData("Risk:ConsoleFilesShown")]
    public void RiskValueOfZeroOrLess_IsAnError_ThatNamesTheSetting(string name)
    {
        var settings = Settings(@"C:\Test");
        switch (name)
        {
            case "Risk:Window": settings.Risk.Window = TimeSpan.Zero; break;
            case "Risk:EntropyIncreaseFilesForFullWeight": settings.Risk.EntropyIncreaseFilesForFullWeight = 0; break;
            case "Risk:SuspiciousSuffixFilesForFullWeight": settings.Risk.SuspiciousSuffixFilesForFullWeight = -1; break;
            default: settings.Risk.ConsoleFilesShown = 0; break;
        }

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains(name, error);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void ARiskWeightOutsideZeroToOneHundred_IsAnError(int weight)
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Weights.Canary = weight;

        // The sum is wrong as well, so there are two errors; the one about the range names the weight.
        Assert.Contains(SettingsValidator.Validate(settings), e => e.Contains("Risk:Weights:Canary") && e.Contains("between 0 and 100"));
    }

    [Fact]
    public void ARiskWeightOfZero_IsValid_ItTurnsTheTypeOff()
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Weights.ChangeRate = 0;
        settings.Risk.Weights.Canary = 40; // the others take over its share: the weights still add up to 100

        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Fact]
    public void WeightsThatDoNotAddUpTo100_AreAnError_ThatSaysWhatTheyAddUpTo()
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Weights.EntropyIncrease = 25; // 105 in total

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("Risk:Weights", error);
        Assert.Contains("add up to 100", error);
        Assert.Contains("105", error);
    }

    [Fact]
    public void WeightsThatAreChosenByTheUser_AreValid_WhenTheyAddUpTo100()
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Weights = new RiskWeights { ChangeRate = 10, EntropyIncrease = 5, SuspiciousSuffix = 25, RansomNote = 20, Canary = 40 };

        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Theory]
    [InlineData(0, 35, 60, "Risk:Thresholds:Info")]
    [InlineData(15, 101, 102, "Risk:Thresholds:Warning")]
    [InlineData(15, 35, 0, "Risk:Thresholds:Critical")]
    public void AThresholdOutsideOneToOneHundred_IsAnError(int info, int warning, int critical, string expectedName)
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Thresholds = new RiskThresholds { Info = info, Warning = warning, Critical = critical };

        Assert.Contains(SettingsValidator.Validate(settings), e => e.Contains(expectedName));
    }

    [Theory]
    [InlineData(35, 35, 60, "Risk:Thresholds:Warning must be higher")]
    [InlineData(40, 35, 60, "Risk:Thresholds:Warning must be higher")]
    [InlineData(15, 60, 60, "Risk:Thresholds:Critical must be higher")]
    [InlineData(15, 70, 60, "Risk:Thresholds:Critical must be higher")]
    public void ThresholdsThatDoNotRise_AreAnError(int info, int warning, int critical, string expected)
    {
        var settings = Settings(@"C:\Test");
        settings.Risk.Thresholds = new RiskThresholds { Info = info, Warning = warning, Critical = critical };

        Assert.Contains(SettingsValidator.Validate(settings), e => e.Contains(expected));
    }

    [Fact]
    public void DefaultCanaryNames_AreValid_AndAreTwoOrdinaryLookingFileNames()
    {
        var settings = Settings(@"C:\Test");

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Equal(["Important-Notes.txt", "Meeting-Notes.txt"], settings.Canary.EffectiveFileNames);
        Assert.DoesNotContain(settings.Canary.EffectiveFileNames, n => n.Contains("canary", StringComparison.OrdinalIgnoreCase) || n.Contains("fileguard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ConfiguredCanaryNames_ReplaceTheDefaults_InsteadOfBeingAddedToThem()
    {
        var settings = Settings(@"C:\Test");
        settings.Canary.FileNames = ["Budget-Draft.txt"];

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Equal(["Budget-Draft.txt"], settings.Canary.EffectiveFileNames);
    }

    [Fact]
    public void NoCanaryNames_IsAnError()
    {
        var settings = Settings(@"C:\Test");
        settings.Canary.FileNames = [];

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("Canary:FileNames", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" notes.txt")]
    [InlineData("notes.txt ")]
    [InlineData("notes.")]
    [InlineData(@"sub\notes.txt")]
    [InlineData("sub/notes.txt")]
    [InlineData(@"C:\notes.txt")]
    [InlineData("notes?.txt")]
    [InlineData("*.txt")]
    public void CanaryNameThatIsNotAPlainFileName_IsAnError(string name)
    {
        var settings = Settings(@"C:\Test");
        settings.Canary.FileNames = ["Good-Name.txt", name];

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("Canary:FileNames[1]", error);
    }

    [Fact]
    public void CanaryNamesThatDifferOnlyInCase_AreDuplicates()
    {
        var settings = Settings(@"C:\Test");
        settings.Canary.FileNames = ["Notes.txt", "NOTES.TXT"];

        var error = Assert.Single(SettingsValidator.Validate(settings));
        Assert.Contains("Canary:FileNames[1]", error);
        Assert.Contains("more than once", error);
    }
}
