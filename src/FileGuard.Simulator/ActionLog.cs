using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileGuard.Simulator;

/// <summary>
/// One thing the simulator did to a file, with the time it did it. "Action" is Created, Overwritten, Renamed or Deleted; for a rename
/// <see cref="NewPath"/> is the name after it. <see cref="FileType"/> is the type of the file, so results can be grouped by type.
/// </summary>
public sealed record SimulatedAction(DateTimeOffset TimeUtc, string Scenario, string Action, string Path, string? NewPath, TestFileType FileType);

/// <summary>
/// The ground truth of an experiment: every action the simulator took, one JSON line each, in the simulator's data directory.
/// An evaluation compares it with what FileGuard reported, for example how many files had already been hit when the first alert came.
/// It is cleared whenever the sandbox is created or reset, so it describes only the latest experiment.
/// </summary>
public sealed class ActionLog(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly object _gate = new();

    public string Path { get; } = path;

    public void Append(SimulatedAction action)
    {
        lock (_gate)
        {
            File.AppendAllText(Path, JsonSerializer.Serialize(action, Options) + Environment.NewLine);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            File.WriteAllText(Path, string.Empty);
        }
    }

    public IReadOnlyList<SimulatedAction> Read()
    {
        lock (_gate)
        {
            return Read(Path);
        }
    }

    public static IReadOnlyList<SimulatedAction> Read(string path) =>
        !File.Exists(path)
            ? []
            : [.. File.ReadAllLines(path)
                .Where(line => line.Length > 0)
                .Select(line => JsonSerializer.Deserialize<SimulatedAction>(line, Options)!)];
}
