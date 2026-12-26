using System.Text.Json;
using System.Text.Json.Serialization;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.Alerts;

/// <summary>
/// The alert output that keeps a permanent record: it appends every alert to a file named alerts.jsonl in the baseline directory, one JSON
/// object per line (the "JSON Lines" format), so the file can be read line by line, searched with ordinary tools, and is never rewritten.
/// A line holds the time, the severity, the score, the evidence and the complete list of affected files. This is the dedicated log of alerts,
/// separate from the console's operational messages; it survives after the console is closed, and unlike the console it never shortens the
/// file list. The baseline directory is created if it does not exist yet.
/// Like the baseline, the file is an ordinary file that a program running as the same user could edit or delete, so it is a record for the
/// user to read and not a tamper-proof one.
/// </summary>
public sealed class JsonLinesAlertLog : IAlertSink
{
    /// <summary>
    /// The name of the alert log inside the baseline directory.
    /// </summary>
    public const string FileName = "alerts.jsonl";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false, // one line per alert
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _directory;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public JsonLinesAlertLog(string baselineDirectory)
    {
        _directory = baselineDirectory;
        Location = Path.Combine(baselineDirectory, FileName);
    }

    /// <summary>
    /// The full path of the alert log file.
    /// </summary>
    public string Location { get; }

    public async Task PublishAsync(Alert alert, CancellationToken cancellationToken = default)
    {
        var line = JsonSerializer.Serialize(AlertLogEntryDto.FromModel(alert), JsonOptions) + Environment.NewLine;

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_directory);
            await File.AppendAllTextAsync(Location, line, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
