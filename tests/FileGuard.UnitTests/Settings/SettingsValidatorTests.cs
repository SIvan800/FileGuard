using FileGuard.Core.Settings;

namespace FileGuard.UnitTests.Settings;

public class SettingsValidatorTests
{
    private const string DefaultBaselineDirectory = @"C:\FileGuardBaseline";

    private static FileGuardSettings SettingsWithBaselineDirectory(string baselineDirectory, params string[] directories) =>
        new() { MonitoredDirectories = [.. directories], BaselineDirectory = baselineDirectory };

    private static FileGuardSettings Settings(params string[] directories) =>
        SettingsWithBaselineDirectory(DefaultBaselineDirectory, directories);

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
}
