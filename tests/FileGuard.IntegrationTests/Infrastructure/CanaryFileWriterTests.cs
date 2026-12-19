using FileGuard.Core.Services;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class CanaryFileWriterTests
{
    private readonly CanaryFileWriter _writer = new();

    [Fact]
    public void NewCanary_IsWrittenWithExactlyTheCanaryBytes_AndOrdinaryAttributes()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("Important-Notes.txt");

        _writer.Write(path, CanaryContent.Bytes, overwriteExisting: false);

        Assert.Equal(CanaryContent.Bytes.ToArray(), File.ReadAllBytes(path));
        var attributes = File.GetAttributes(path);
        Assert.False(attributes.HasFlag(FileAttributes.Hidden));
        Assert.False(attributes.HasFlag(FileAttributes.System));
        Assert.False(attributes.HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void NewCanary_NeverReplacesAFileThatAppearedInTheMeantime()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("Important-Notes.txt", "the user's own text");

        Assert.Throws<IOException>(() => _writer.Write(path, CanaryContent.Bytes, overwriteExisting: false));

        Assert.Equal("the user's own text", File.ReadAllText(path));
    }

    [Fact]
    public void Restore_ReplacesTheWholeContent_EvenWhenTheOldFileWasLonger()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("Important-Notes.txt", new byte[CanaryContent.Bytes.Length * 3]);

        _writer.Write(path, CanaryContent.Bytes, overwriteExisting: true);

        Assert.Equal(CanaryContent.Bytes.ToArray(), File.ReadAllBytes(path)); // no leftover tail of the old content
    }

    [Fact]
    public void Restore_CanCreateAMissingFile()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("Meeting-Notes.txt");

        _writer.Write(path, CanaryContent.Bytes, overwriteExisting: true);

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void WritingIntoAMissingDirectory_Fails_InsteadOfCreatingTheDirectory()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine(@"missing\Important-Notes.txt");

        Assert.Throws<DirectoryNotFoundException>(() => _writer.Write(path, CanaryContent.Bytes, overwriteExisting: false));

        Assert.False(Directory.Exists(temp.Combine("missing")));
    }

    [Fact]
    public void WritingToAFileThatAnotherProgramHasOpen_FailsWithAnIOException()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("Important-Notes.txt", "old");
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.Throws<IOException>(() => _writer.Write(path, CanaryContent.Bytes, overwriteExisting: true));
    }
}
