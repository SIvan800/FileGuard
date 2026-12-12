using System.Security.AccessControl;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class FileEnumeratorTests
{
    private readonly FileEnumerator _enumerator = new();

    [Fact]
    public void EmptyDirectory_HasNoFiles()
    {
        using var temp = new TempDirectory();

        var result = _enumerator.Enumerate([temp.Root]);

        Assert.Empty(result.Files);
        Assert.Empty(result.UnreadableDirectories);
    }

    [Fact]
    public void FindsFilesInSubdirectories_WithSizeAndTime_SortedByPath()
    {
        using var temp = new TempDirectory();
        var top = temp.CreateFile("b.txt", "12345");
        var nested = temp.CreateFile(@"a\deeper\c.jpg", "123");
        var before = DateTime.UtcNow.AddMinutes(-1);

        var result = _enumerator.Enumerate([temp.Root]);

        Assert.Equal([nested, top], result.Files.Select(f => f.Path));
        Assert.Equal([3L, 5L], result.Files.Select(f => f.SizeBytes));
        Assert.All(result.Files, f => Assert.True(f.LastWriteTimeUtc > before));
    }

    [Fact]
    public void CombinesSeveralMonitoredDirectories()
    {
        using var temp = new TempDirectory();
        var first = temp.CreateFile(@"one\a.txt");
        var second = temp.CreateFile(@"two\b.txt");
        temp.CreateFile(@"three\ignored.txt");

        var result = _enumerator.Enumerate([temp.Combine("one"), temp.Combine("two")]);

        Assert.Equal([first, second], result.Files.Select(f => f.Path));
    }

    [Fact]
    public void IncludesHiddenAndSystemFiles()
    {
        using var temp = new TempDirectory();
        var hidden = temp.CreateFile("hidden.txt");
        var system = temp.CreateFile("system.dat");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.System | FileAttributes.Hidden);

        var result = _enumerator.Enumerate([temp.Root]);

        Assert.Equal([hidden, system], result.Files.Select(f => f.Path));
    }

    [Fact]
    public void DoesNotFollowDirectoryLinks_SoLinksCannotCauseLoopsOrDuplicates()
    {
        using var temp = new TempDirectory();
        var real = temp.CreateFile(@"monitored\real.txt");
        var outside = temp.CreateDirectory("outside");
        temp.CreateFile(@"outside\elsewhere.txt");
        var toOutside = temp.CreateJunction(@"monitored\link-to-outside", outside);
        var toParent = temp.CreateJunction(@"monitored\loop", temp.Root);

        try
        {
            var result = _enumerator.Enumerate([temp.Combine("monitored")]);

            Assert.Equal([real], result.Files.Select(f => f.Path));
            Assert.Empty(result.UnreadableDirectories);
        }
        finally
        {
            Directory.Delete(toOutside);
            Directory.Delete(toParent);
        }
    }

    [Fact]
    public void DirectoryThatCannotBeListed_IsReported_AndTheRestIsStillScanned()
    {
        using var temp = new TempDirectory();
        var open = temp.CreateFile(@"open\a.txt");
        temp.CreateFile(@"secret\b.txt");
        var secretDirectory = temp.Combine("secret");
        using var denied = DeniedAccess.ToDirectory(secretDirectory, FileSystemRights.ListDirectory);

        var result = _enumerator.Enumerate([temp.Root]);

        Assert.Equal([open], result.Files.Select(f => f.Path));
        var unreadable = Assert.Single(result.UnreadableDirectories);
        Assert.Equal(secretDirectory, unreadable.Path);
        Assert.Equal("Access denied", unreadable.Reason);
    }
}
