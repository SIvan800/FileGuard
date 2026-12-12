using System.Diagnostics;
using System.Text;

namespace FileGuard.IntegrationTests.Support;

/// <summary>
/// A test helper that gives each test its own empty directory under the system temp directory, so tests can work with real files
/// without ever touching the user's directories. The directory, and everything created in it, is deleted again when the test ends.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), "FileGuardTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(string relativePath) => Path.Combine(Root, relativePath);

    public string CreateDirectory(string relativePath)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    public string CreateFile(string relativePath, string content = "content") =>
        CreateFile(relativePath, Encoding.UTF8.GetBytes(content));

    public string CreateFile(string relativePath, byte[] content)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>
    /// Creates a directory junction (a directory link that needs no special privileges), used to test that FileGuard does not follow links.
    /// </summary>
    public string CreateJunction(string relativeLink, string target)
    {
        var link = Combine(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);

        var startInfo = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using var process = Process.Start(startInfo)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not create a junction at {link}.");
        }

        return link;
    }

    public void Dispose()
    {
        try
        {
            // Hidden, system and read-only files would otherwise block the delete.
            foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }))
            {
                file.Attributes = FileAttributes.Normal;
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving a temp directory behind is not worth failing a test.
        }
    }
}
