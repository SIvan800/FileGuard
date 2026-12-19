using System.IO.Enumeration;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Detection;

/// <summary>
/// The detector for ransom notes: ransomware drops a text or HTML file with its demand, often in every directory it encrypts,
/// and these files tend to have recognisable names. It looks only at created and renamed files (a note is a new file) and tests the file name,
/// without its directory and without regard to case, against the configured patterns, using .NET's built-in wildcard matching
/// (* for any characters, ? for one character), so no regular expressions are involved.
/// It reports the first pattern that matches. It looks at the name only, so an ordinary file that happens to be called like a note is also
/// reported; that is why the result is evidence for the risk score (RiskScorer) and not an alert.
/// </summary>
public sealed class RansomNoteDetector(DetectionSettings settings) : IFileChangeDetector
{
    private readonly string[] _patterns = [.. settings.RansomNotePatterns];

    public IReadOnlyList<DetectionSignal> Inspect(FileChange change)
    {
        if (change.Type is not (ChangeType.Created or ChangeType.Renamed))
        {
            return [];
        }

        var name = Path.GetFileName(change.Path);

        foreach (var pattern in _patterns)
        {
            if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true))
            {
                return [new RansomNoteSignal(change.Path, change.DetectedAt, pattern, change.OldPath)];
            }
        }

        return [];
    }
}
