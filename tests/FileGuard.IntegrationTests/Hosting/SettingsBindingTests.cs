using System.Text;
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
