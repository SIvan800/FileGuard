using FileGuard.Core.Models;

namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// Short builders for the small records that most pipeline tests need (a baseline, a baseline entry, a successful read),
/// so each test shows only the values that matter to it.
/// </summary>
public static class TestData
{
    public static readonly DateTime Time1 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime Time2 = new(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc);

    public static BaselineEntry Entry(string path, string? sha, long size = 10, DateTime? lastWrite = null) =>
        new(path, Path.GetExtension(path).ToLowerInvariant(), size, lastWrite ?? Time1,
            sha is null ? FileReadStatus.Locked : FileReadStatus.Success, sha, sha is null ? null : 4.0);

    public static Baseline BaselineOf(params BaselineEntry[] entries) =>
        new(Time1, [@"C:\Docs"], entries, []);

    public static FileReadResult Ok(string sha, long size = 10, DateTime? lastWrite = null) =>
        FileReadResult.Success(new FileFingerprint(sha, size, 4.0), lastWrite ?? Time1);

    public static FileReadResult Status(FileReadStatus status) => FileReadResult.Failure(status);
}
