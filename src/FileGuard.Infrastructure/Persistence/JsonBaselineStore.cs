using System.Text.Json;
using System.Text.Json.Serialization;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Infrastructure.Persistence;

/// <summary>
/// The component that keeps the baseline between runs. It stores the baseline as a file named baseline.json
/// inside the baseline directory, and loads it again the next time FileGuard starts.
/// The rest of the program only knows the IBaselineStore contract, so this is the single place that knows
/// the baseline is kept as JSON.
/// Saving is safe against crashes: the new content is first written to a temporary file and then replaces the old file
/// in one step, so baseline.json is never left half-written.
/// </summary>
public sealed class JsonBaselineStore : IBaselineStore
{
    private const string FileName = "baseline.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, // so the file is readable by a person
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _baselineDirectory;

    public JsonBaselineStore(string baselineDirectory)
    {
        _baselineDirectory = baselineDirectory;
        Location = Path.Combine(baselineDirectory, FileName);
    }

    public string Location { get; }

    /// <summary>
    /// Loads the saved baseline, or returns null if there is none yet. A damaged file, or one written by an
    /// incompatible version of FileGuard, is reported as an InvalidDataException that names the file.
    /// </summary>
    public async Task<Baseline?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(Location))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(Location);
            var dto = await JsonSerializer.DeserializeAsync<BaselineFileDto>(stream, JsonOptions, cancellationToken);

            if (dto is null)
            {
                throw new InvalidDataException($"{Location} is empty.");
            }

            if (dto.SchemaVersion != BaselineFileDto.CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    $"{Location} has format version {dto.SchemaVersion}, but this version of FileGuard understands version {BaselineFileDto.CurrentSchemaVersion}.");
            }

            return dto.ToModel();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{Location} is damaged and cannot be read: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Saves the baseline, replacing any previous one. The baseline directory is created if it does not exist.
    /// </summary>
    public async Task SaveAsync(Baseline baseline, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_baselineDirectory);
        var temporaryPath = Location + ".tmp";

        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, BaselineFileDto.FromModel(baseline), JsonOptions, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, Location, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }
}
