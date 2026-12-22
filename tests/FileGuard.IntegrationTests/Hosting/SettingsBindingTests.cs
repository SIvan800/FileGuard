using System.Text;
using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Configuration;

namespace FileGuard.IntegrationTests.Hosting;

/// <summary>
/// Tests that the text of appsettings.json becomes the right settings object. The binding is done by the .NET configuration system,
/// which has habits that are easy to get wrong (a list that already has items gets the file's items added to it), so what actually ends up
/// in the settings is checked here, using the real file that ships with FileGuard as well as small examples.
/// </summary>
public class SettingsBindingTests
{
    private static FileGuardSettings Bind(string json)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build();

        return configuration.GetSection("FileGuard").Get<FileGuardSettings>() ?? new FileGuardSettings();
    }

    private static string ShippedAppSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FileGuard.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, "src", "FileGuard.Cli", "appsettings.json"));
    }

    [Fact]
    public void FileActivityRulesInTheFile_ReplaceTheDefaults_InsteadOfBeingAddedToThem()
    {
        var settings = Bind("""
            { "FileGuard": { "FileActivity": { "Rules": [
                { "Window": "00:00:30", "Threshold": 7 },
                { "Window": "00:10:00", "Threshold": 70 },
                { "Window": "01:00:00", "Threshold": 700 } ] } } }
            """);

        var rules = settings.FileActivity.EffectiveRules;

        Assert.Equal(3, rules.Count);
        Assert.Equal(TimeSpan.FromSeconds(30), rules[0].Window);
        Assert.Equal(7, rules[0].Threshold);
        Assert.Equal(TimeSpan.FromHours(1), rules[2].Window);
    }

    [Fact]
    public void WithoutFileActivityRules_TheDefaultTwoWindowsAreUsed()
    {
        var settings = Bind("""{ "FileGuard": { "MonitoredDirectories": [] } }""");

        Assert.Equal(2, settings.FileActivity.EffectiveRules.Count);
    }

    [Fact]
    public void DetectionSettingsInTheFile_AreBound()
    {
        var settings = Bind("""
            { "FileGuard": { "Detection": {
                "EntropyIncrease": { "MinimumIncrease": 1.5, "MinimumFileSizeBytes": 4096 },
                "SuspiciousSuffixes": [ ".abc", ".xyz" ],
                "RansomNotePatterns": [ "*NOTE*" ] } } }
            """);

        Assert.Equal(1.5, settings.Detection.EntropyIncrease.MinimumIncrease);
        Assert.Equal(4096, settings.Detection.EntropyIncrease.MinimumFileSizeBytes);
        Assert.Equal([".abc", ".xyz"], settings.Detection.SuspiciousSuffixes);
        Assert.Equal(["*NOTE*"], settings.Detection.RansomNotePatterns);
    }

    [Fact]
    public void WithoutADetectionSection_ThePlaceholdersAreUsed_AndTheListsAreEmpty()
    {
        var settings = Bind("""{ "FileGuard": { "MonitoredDirectories": [] } }""");

        Assert.Equal(2.0, settings.Detection.EntropyIncrease.MinimumIncrease);
        Assert.Equal(1024, settings.Detection.EntropyIncrease.MinimumFileSizeBytes);
        Assert.Empty(settings.Detection.SuspiciousSuffixes);
        Assert.Empty(settings.Detection.RansomNotePatterns);
    }

    [Fact]
    public void CanaryNamesInTheFile_ReplaceTheDefaults_InsteadOfBeingAddedToThem()
    {
        var settings = Bind("""{ "FileGuard": { "Canary": { "FileNames": [ "Budget-Draft.txt" ] } } }""");

        Assert.Equal(["Budget-Draft.txt"], settings.Canary.EffectiveFileNames);
    }

    [Fact]
    public void WithoutACanarySection_TheTwoDefaultNamesAreUsed()
    {
        var settings = Bind("""{ "FileGuard": { "MonitoredDirectories": [] } }""");

        Assert.Equal(["Important-Notes.txt", "Meeting-Notes.txt"], settings.Canary.EffectiveFileNames);
    }

    [Fact]
    public void ShippedAppSettings_NameTheTwoDefaultCanaries()
    {
        var settings = Bind(ShippedAppSettings());

        Assert.Equal(["Important-Notes.txt", "Meeting-Notes.txt"], settings.Canary.EffectiveFileNames);
    }

    [Fact]
    public void RiskSettingsInTheFile_AreBound()
    {
        var settings = Bind("""
            { "FileGuard": { "Risk": {
                "Window": "00:02:30", "EntropyIncreaseFilesForFullWeight": 7, "SuspiciousSuffixFilesForFullWeight": 4,
                "ConsoleFilesShown": 3,
                "Weights": { "ChangeRate": 10, "EntropyIncrease": 20, "SuspiciousSuffix": 25, "RansomNote": 5, "Canary": 40 },
                "Thresholds": { "Info": 10, "Warning": 30, "Critical": 70 } } } }
            """);

        Assert.Equal(TimeSpan.FromSeconds(150), settings.Risk.Window);
        Assert.Equal(7, settings.Risk.EntropyIncreaseFilesForFullWeight);
        Assert.Equal(4, settings.Risk.SuspiciousSuffixFilesForFullWeight);
        Assert.Equal(3, settings.Risk.ConsoleFilesShown);
        Assert.Equal(10, settings.Risk.Weights.ChangeRate);
        Assert.Equal(20, settings.Risk.Weights.EntropyIncrease);
        Assert.Equal(25, settings.Risk.Weights.SuspiciousSuffix);
        Assert.Equal(5, settings.Risk.Weights.RansomNote);
        Assert.Equal(40, settings.Risk.Weights.Canary);
        Assert.Equal(10, settings.Risk.Thresholds.Info);
        Assert.Equal(30, settings.Risk.Thresholds.Warning);
        Assert.Equal(70, settings.Risk.Thresholds.Critical);
    }

    [Fact]
    public void WithoutARiskSection_ThePlaceholdersAreUsed()
    {
        var settings = Bind("""{ "FileGuard": { "MonitoredDirectories": [] } }""");

        Assert.Equal(TimeSpan.FromMinutes(5), settings.Risk.Window);
        Assert.Equal(1, settings.Risk.EntropyIncreaseFilesForFullWeight);
        Assert.Equal(1, settings.Risk.SuspiciousSuffixFilesForFullWeight);
        Assert.Equal(10, settings.Risk.ConsoleFilesShown);
        Assert.Equal((20, 20, 20, 20, 20), (settings.Risk.Weights.ChangeRate, settings.Risk.Weights.EntropyIncrease, settings.Risk.Weights.SuspiciousSuffix, settings.Risk.Weights.RansomNote, settings.Risk.Weights.Canary));
        Assert.Equal((15, 35, 60), (settings.Risk.Thresholds.Info, settings.Risk.Thresholds.Warning, settings.Risk.Thresholds.Critical));
    }

    [Fact]
    public void ShippedAppSettings_HaveTheRiskPlaceholders()
    {
        var settings = Bind(ShippedAppSettings());

        Assert.Equal(TimeSpan.FromMinutes(5), settings.Risk.Window);
        Assert.Equal(1, settings.Risk.EntropyIncreaseFilesForFullWeight);
        Assert.Equal(1, settings.Risk.SuspiciousSuffixFilesForFullWeight);
        Assert.Equal(10, settings.Risk.ConsoleFilesShown);
        Assert.Equal((20, 20, 20, 20, 20), (settings.Risk.Weights.ChangeRate, settings.Risk.Weights.EntropyIncrease, settings.Risk.Weights.SuspiciousSuffix, settings.Risk.Weights.RansomNote, settings.Risk.Weights.Canary));
        Assert.Equal((15, 35, 60), (settings.Risk.Thresholds.Info, settings.Risk.Thresholds.Warning, settings.Risk.Thresholds.Critical));
    }

    // The lists that were reviewed and approved. The shipped appsettings.json must contain exactly these, no more and no fewer.
    private static readonly string[] ApprovedSuffixes =
    [
        ".wncry", ".wcry", ".locky", ".aesir", ".cerber", ".cerber2", ".ryk", ".rcrypted", ".djvu", ".gdcb", ".krab", ".dharma",
        ".akira", ".powerranges", ".basta", ".bianlian", ".rhysida", ".marlock01", ".matlock20", ".helpmeencedfiles", ".VforVendetta",
    ];

    private static readonly string[] ApprovedNotePatterns =
    [
        "*HOW?TO?DECRYPT*", "*HOW?TO?RECOVER*", "*RESTORE?YOUR?FILES*", "*RESTORE?MY?FILES*", "*YOUR?FILES?ARE?ENCRYPTED*",
        "@Please_Read_Me@.txt", "RyukReadMe.*", "C??pReadMe.txt",
    ];

    [Fact]
    public void ShippedAppSettings_HaveThePlaceholderEntropyValues_AndExactlyTheApprovedLists()
    {
        var settings = Bind(ShippedAppSettings());

        Assert.Equal(2.0, settings.Detection.EntropyIncrease.MinimumIncrease);
        Assert.Equal(1024, settings.Detection.EntropyIncrease.MinimumFileSizeBytes);
        Assert.Equal(ApprovedSuffixes, settings.Detection.SuspiciousSuffixes);
        Assert.Equal(ApprovedNotePatterns, settings.Detection.RansomNotePatterns);
    }

    [Theory]
    [InlineData(@"C:\Docs\report.docx.wncry", true)]
    [InlineData(@"C:\Docs\photo.WCRY", true)]
    [InlineData(@"C:\Docs\a.vforvendetta", true)]
    [InlineData(@"C:\Docs\a.cerber2", true)]
    [InlineData(@"C:\Docs\a.locked", false)] // generic suffixes are deliberately not on the list
    [InlineData(@"C:\Docs\a.enc", false)]
    [InlineData(@"C:\Docs\a.encrypted", false)]
    [InlineData(@"C:\Docs\a.sage", false)] // used by other software
    [InlineData(@"C:\Docs\report.docx", false)]
    [InlineData(@"C:\Docs\archive.zip", false)]
    public void ShippedSuffixList_ReportsFamilySuffixes_AndNotGenericOnes(string path, bool reported)
    {
        var detector = new SuffixDetector(Bind(ShippedAppSettings()).Detection);

        var signals = detector.Inspect(NewFile(path));

        Assert.Equal(reported, signals.Count == 1);
    }

    [Theory]
    [InlineData("HOW_TO_DECRYPT.txt", true)]
    [InlineData("how to decrypt your files.html", true)]
    [InlineData("HOW_TO_RECOVER_DATA.html", true)]
    [InlineData("How To Restore Your Files.txt", true)]
    [InlineData("!!!-Restore-My-Files-!!!.txt", true)]
    [InlineData("README_YOUR_FILES_ARE_ENCRYPTED.txt", true)]
    [InlineData("@Please_Read_Me@.txt", true)]
    [InlineData("RyukReadMe.txt", true)]
    [InlineData("RyukReadMe.html", true)]
    [InlineData("ClopReadMe.txt", true)]
    [InlineData("Cl0pReadMe.txt", true)]
    [InlineData("CIopReadMe.txt", true)]
    [InlineData("readme.txt", false)]
    [InlineData("README.txt", false)]
    [InlineData("how_to_install.txt", false)]
    [InlineData("how_to_cook.txt", false)]
    [InlineData("restore_points.log", false)]
    [InlineData("Please read me.txt", false)]
    [InlineData("Your_Files_Backup.zip", false)]
    [InlineData("Decryption_Guide.pdf", false)]
    [InlineData("ReadMe.txt", false)]
    public void ShippedNotePatterns_ReportKnownNoteNames_AndNotOrdinaryOnes(string fileName, bool reported)
    {
        var detector = new RansomNoteDetector(Bind(ShippedAppSettings()).Detection);

        var signals = detector.Inspect(NewFile(Path.Combine(@"C:\Docs", fileName)));

        Assert.Equal(reported, signals.Count == 1);
    }

    private static FileChange NewFile(string path) =>
        new(ChangeType.Created, path, null, DateTimeOffset.UnixEpoch, new FileFingerprint("00", 100, 4.0), null);

    [Fact]
    public void ShippedAppSettings_LoadAndAreValid_ApartFromTheDirectoriesTheUserMustFillIn()
    {
        var settings = Bind(ShippedAppSettings());
        settings.BaselineDirectory = @"C:\FileGuardBaseline";

        var errors = SettingsValidator.Validate(settings);

        var error = Assert.Single(errors); // the only problem is that no monitored directory is configured yet
        Assert.Contains("No monitored directories", error);
        Assert.Equal(2, settings.FileActivity.EffectiveRules.Count);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.FileActivity.EffectiveRules[0].Window);
        Assert.Equal(TimeSpan.FromMinutes(5), settings.FileActivity.EffectiveRules[1].Window);
        Assert.Equal(TimeSpan.FromSeconds(1), settings.Pipeline.RetryDelay);
        Assert.Equal(TimeSpan.FromHours(6), settings.Reconciliation.FullRehashInterval);
    }
}
