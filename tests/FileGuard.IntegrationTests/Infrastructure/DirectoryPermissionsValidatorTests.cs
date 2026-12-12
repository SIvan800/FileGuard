using System.Security.AccessControl;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class DirectoryPermissionsValidatorTests
{
    private readonly DirectoryPermissionsValidator _validator = new();

    private static FileGuardSettings SettingsFor(string baselineDirectory, params string[] directories) =>
        new() { MonitoredDirectories = [.. directories], BaselineDirectory = baselineDirectory };

    [Fact]
    public void UsableDirectories_HaveNoErrors_AndNothingIsLeftBehind()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateDirectory("first");
        var second = temp.CreateDirectory("second");
        var baseline = temp.Combine("baseline");

        var errors = _validator.Validate(SettingsFor(baseline, first, second));

        Assert.Empty(errors);
        Assert.Empty(Directory.GetFileSystemEntries(first));
        Assert.Empty(Directory.GetFileSystemEntries(second));
        Assert.Empty(Directory.GetFileSystemEntries(baseline));
    }

    [Fact]
    public void MissingBaselineDirectory_IsCreated()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var baseline = temp.Combine(@"deep\baseline");

        var errors = _validator.Validate(SettingsFor(baseline, monitored));

        Assert.Empty(errors);
        Assert.True(Directory.Exists(baseline));
    }

    [Fact]
    public void MissingMonitoredDirectory_IsReported()
    {
        using var temp = new TempDirectory();
        var missing = temp.Combine("missing");

        var errors = _validator.Validate(SettingsFor(temp.Combine("baseline"), missing));

        var error = Assert.Single(errors);
        Assert.Contains(missing, error);
        Assert.Contains("does not exist", error);
    }

    [Fact]
    public void MonitoredPathThatIsAFile_IsReported()
    {
        using var temp = new TempDirectory();
        var file = temp.CreateFile("notes.txt");

        var errors = _validator.Validate(SettingsFor(temp.Combine("baseline"), file));

        var error = Assert.Single(errors);
        Assert.Contains("is not a directory", error);
    }

    [Fact]
    public void DirectoryThatCannotBeListed_IsReported()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        using var denied = DeniedAccess.ToDirectory(monitored, FileSystemRights.ListDirectory);

        var errors = _validator.Validate(SettingsFor(temp.Combine("baseline"), monitored));

        Assert.Contains(errors, e => e.Contains("cannot be read") && e.Contains(monitored));
    }

    [Fact]
    public void DirectoryWhereNothingCanBeCreated_ReportsTheFileAndTheDirectoryProblem()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        using var denied = DeniedAccess.ToDirectory(monitored, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories);

        var errors = _validator.Validate(SettingsFor(temp.Combine("baseline"), monitored));

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("test file") && e.Contains("access denied"));
        Assert.Contains(errors, e => e.Contains("test directory") && e.Contains("access denied"));
    }

    [Fact]
    public void BaselineDirectoryThatCannotBeWritten_IsReported()
    {
        using var temp = new TempDirectory();
        var monitored = temp.CreateDirectory("monitored");
        var baseline = temp.CreateDirectory("baseline");
        using var denied = DeniedAccess.ToDirectory(baseline, FileSystemRights.CreateFiles);

        var errors = _validator.Validate(SettingsFor(baseline, monitored));

        var error = Assert.Single(errors);
        Assert.Contains("baseline directory", error);
        Assert.Contains("not writable", error);
    }

    [Fact]
    public void ProblemsInEveryDirectoryAreReported_NotOnlyTheFirst()
    {
        using var temp = new TempDirectory();
        var good = temp.CreateDirectory("good");

        var errors = _validator.Validate(SettingsFor(
            temp.Combine("baseline"), temp.Combine("missing1"), good, temp.Combine("missing2")));

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("missing1"));
        Assert.Contains(errors, e => e.Contains("missing2"));
    }
}
