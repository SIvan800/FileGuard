using System.Text;

namespace FileGuard.Simulator;

/// <summary>
/// What a running scenario works with: the sandbox files, the options the user gave, and a few helpers that most scenarios share
/// (choosing the files to attack, waiting between files, leaving a note).
/// </summary>
public sealed class SimulationContext(SandboxFiles files, ScenarioOptions options, CancellationToken cancellationToken)
{
    public const string NoteFileName = "HOW_TO_DECRYPT.txt";

    private readonly HashSet<string> _notedDirectories = new(StringComparer.OrdinalIgnoreCase);

    public SandboxFiles Files { get; } = files;

    public ScenarioOptions Options { get; } = options;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>
    /// The files to attack, in a fixed order: the borrowed canary files first (if the user asked for them, whatever types were selected),
    /// then the files on the list of the selected types, by path. At most <paramref name="defaultCount"/> of them, or the number the user gave;
    /// null means all.
    /// </summary>
    public IReadOnlyList<string> SelectTargets(int? defaultCount = null)
    {
        var targets = Files.BorrowedPaths.Concat(Files.ListedPathsOf(Options.Types));
        var count = Options.Files ?? defaultCount;
        return [.. count is null ? targets : targets.Take(count.Value)];
    }

    public async Task PauseAsync(TimeSpan defaultDelay)
    {
        var delay = Options.Delay ?? defaultDelay;
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, CancellationToken);
        }

        CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Leaves one note file in the directory, the first time a file in that directory is attacked, if the user asked for notes.
    /// The text says that it is a simulation.
    /// </summary>
    public void DropNoteIn(string directory)
    {
        if (!Options.DropNote || !_notedDirectories.Add(directory))
        {
            return;
        }

        var text = "SIMULATION. This file was left by FileGuard.Simulator to test FileGuard. Nothing was stolen and nothing is demanded.\n";
        Files.Create(Path.Combine(directory, NoteFileName), Encoding.ASCII.GetBytes(text));
    }
}
