using System.Text.Json.Serialization;
using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.Persistence;

/// <summary>
/// The layout of baseline.json on disk. It is kept separate from the Baseline model on purpose, so the file format
/// and its version number can change without affecting the rest of the program.
/// Only JsonBaselineStore uses it: it converts a Baseline into this shape to save, and back to a Baseline when loading.
/// </summary>
public class BaselineFileDto
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public DateTime CreatedUtc { get; set; }

    public List<string> MonitoredDirectories { get; set; } = [];

    public List<BaselineEntryDto> Entries { get; set; } = [];

    public List<UnreadableDirectoryDto> UnreadableDirectories { get; set; } = [];

    /// <summary>
    /// Converts a Baseline into the shape that is written to the file.
    /// </summary>
    public static BaselineFileDto FromModel(Baseline baseline) => new()
    {
        CreatedUtc = baseline.CreatedUtc,
        MonitoredDirectories = [.. baseline.MonitoredDirectories],
        Entries = [.. baseline.Entries.Select(e => new BaselineEntryDto
        {
            Path = e.Path,
            Suffix = e.Suffix,
            SizeBytes = e.SizeBytes,
            LastWriteTimeUtc = e.LastWriteTimeUtc,
            ReadStatus = e.ReadStatus,
            Sha256 = e.Sha256,
            Entropy = e.Entropy,
            IsCanary = e.IsCanary,
        })],
        UnreadableDirectories = [.. baseline.UnreadableDirectories.Select(f => new UnreadableDirectoryDto { Path = f.Path, Reason = f.Reason })],
    };

    /// <summary>
    /// Converts what was read from the file back into a Baseline. Missing values, for example from a file
    /// edited by hand, become empty instead of causing a crash.
    /// </summary>
    public Baseline ToModel() => new(
        CreatedUtc,
        [.. MonitoredDirectories ?? []],
        [.. (Entries ?? []).Select(e => new BaselineEntry(
            e.Path ?? "",
            e.Suffix ?? "",
            e.SizeBytes,
            e.LastWriteTimeUtc,
            e.ReadStatus,
            e.Sha256,
            e.Entropy,
            e.IsCanary))],
        [.. (UnreadableDirectories ?? []).Select(f => new UnreadableDirectory(f.Path ?? "", f.Reason ?? ""))]);
}

/// <summary>
/// The file layout of one baseline entry. It mirrors BaselineEntry.
/// </summary>
public class BaselineEntryDto
{
    public string Path { get; set; } = "";

    /// <summary>
    /// The file's suffix. In the file it is still stored under its original name, "extension" (the store writes names in camelCase),
    /// so baselines saved by earlier versions keep loading and the format does not change. The name is written out here because
    /// JsonPropertyName replaces the store's naming rule: it must be exactly the lowercase name that is on disk.
    /// </summary>
    [JsonPropertyName("extension")]
    public string Suffix { get; set; } = "";

    public long SizeBytes { get; set; }

    public DateTime LastWriteTimeUtc { get; set; }

    public FileReadStatus ReadStatus { get; set; }

    public string? Sha256 { get; set; }

    public double? Entropy { get; set; }

    /// <summary>
    /// True for the canary files that FileGuard planted. It is written only when true, so the entries of ordinary files look exactly as they did
    /// before canaries existed, and a baseline file from before canaries (which has no such field) loads with false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsCanary { get; set; }
}

/// <summary>
/// The file layout of one unreadable directory. It mirrors UnreadableDirectory.
/// </summary>
public class UnreadableDirectoryDto
{
    public string Path { get; set; } = "";

    public string Reason { get; set; } = "";
}
