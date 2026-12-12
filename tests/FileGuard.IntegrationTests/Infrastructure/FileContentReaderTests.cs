using System.Security.AccessControl;
using System.Security.Cryptography;
using FileGuard.Core.Models;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.IntegrationTests.Support;

namespace FileGuard.IntegrationTests.Infrastructure;

public class FileContentReaderTests
{
    private readonly FileContentReader _reader = new();

    [Fact]
    public async Task ReadableFile_GivesHashSizeAndEntropy()
    {
        using var temp = new TempDirectory();
        var content = new byte[256 * 8];
        for (var i = 0; i < content.Length; i++)
        {
            content[i] = (byte)i;
        }

        var path = temp.CreateFile("data.bin", content);

        var result = await _reader.ReadAsync(path);

        Assert.Equal(FileReadStatus.Success, result.Status);
        var fingerprint = Assert.IsType<FileFingerprint>(result.Fingerprint);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), fingerprint.Sha256);
        Assert.Equal(content.Length, fingerprint.SizeBytes);
        Assert.Equal(8.0, fingerprint.Entropy, precision: 10);
    }

    [Fact]
    public async Task MissingFile_IsNotFound()
    {
        using var temp = new TempDirectory();

        var result = await _reader.ReadAsync(temp.Combine("missing.txt"));

        Assert.Equal(FileReadStatus.NotFound, result.Status);
        Assert.Null(result.Fingerprint);
    }

    [Fact]
    public async Task MissingDirectoryInPath_IsNotFound()
    {
        using var temp = new TempDirectory();

        var result = await _reader.ReadAsync(temp.Combine(@"no-such-directory\file.txt"));

        Assert.Equal(FileReadStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task FileAnotherProgramIsWriting_CanStillBeRead_BecauseOfTheShareFlags()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("log.txt", "first line");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        var result = await _reader.ReadAsync(path);

        Assert.Equal(FileReadStatus.Success, result.Status);
        Assert.Equal(10, result.Fingerprint!.SizeBytes);
    }

    [Fact]
    public async Task FileLockedExclusively_IsLocked_AndTheLockIsNotDisturbed()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("locked.txt");
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = await _reader.ReadAsync(path);

        Assert.Equal(FileReadStatus.Locked, result.Status);
        Assert.Null(result.Fingerprint);
    }

    [Fact]
    public async Task FileWeAreNotAllowedToRead_IsAccessDenied()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("private.txt");
        using var denied = DeniedAccess.ToFile(path, FileSystemRights.ReadData);

        var result = await _reader.ReadAsync(path);

        Assert.Equal(FileReadStatus.AccessDenied, result.Status);
    }

    [Fact]
    public async Task CancelledToken_StopsTheRead()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("data.txt");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reader.ReadAsync(path, cancellation.Token));
    }

    [Fact]
    public async Task SuccessfulRead_CarriesTheFilesModificationTime()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("a.txt");

        var result = await _reader.ReadAsync(path);

        Assert.Equal(File.GetLastWriteTimeUtc(path), result.LastWriteTimeUtc);
    }

    [Fact]
    public async Task Directory_IsReportedAsADirectory()
    {
        using var temp = new TempDirectory();
        var directory = temp.CreateDirectory("sub");

        var result = await _reader.ReadAsync(directory);

        Assert.Equal(FileReadStatus.IsDirectory, result.Status);
    }

    [Fact]
    public async Task FileThatChangesWhileItIsRead_IsReportedAsUnstable()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("busy.bin", new byte[20 * 1024 * 1024]);
        using var stop = new CancellationTokenSource();

        // Another program keeps touching the file while FileGuard reads it.
        var writer = Task.Run(async () =>
        {
            var tick = 0L;
            while (!stop.IsCancellationRequested)
            {
                File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(++tick));
                await Task.Delay(1);
            }
        });

        try
        {
            var sawUnstable = false;
            for (var attempt = 0; attempt < 30 && !sawUnstable; attempt++)
            {
                sawUnstable = (await _reader.ReadAsync(path)).Status == FileReadStatus.Unstable;
            }

            Assert.True(sawUnstable, "A file that changes during the read must not be reported as a clean read.");
        }
        finally
        {
            await stop.CancelAsync();
            await writer;
        }
    }

    [Fact]
    public async Task FileThatDoesNotChange_IsNeverUnstable()
    {
        using var temp = new TempDirectory();
        var path = temp.CreateFile("quiet.bin", new byte[5 * 1024 * 1024]);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.Equal(FileReadStatus.Success, (await _reader.ReadAsync(path)).Status);
        }
    }
}
