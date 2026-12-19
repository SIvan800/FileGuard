using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Detection;

/// <summary>
/// The detector for the way ransomware renames its victims' files. It applies two rules, and only to created and renamed files.
/// First, a created or renamed file whose suffix is on the configured list of suspicious suffixes is reported.
/// Second, a rename that changed the suffix of a known file is reported. "Known" means the change carries a baseline entry for the old path,
/// so the temporary files that programs such as Word create and rename while saving (which the baseline never knew) stay quiet.
/// A change that matches both rules gives a single signal with both rules recorded, so the same rename is not counted twice.
/// Suffixes are compared without regard to case, and only the last one counts: "report.docx.locked" has the suffix ".locked", which is how
/// a ransomware that appends its marker is recognised by the list; recognising the original name inside it is deliberately not attempted.
/// A legitimate rename (a user changing .txt to .md) also gives a signal. That is acceptable because a signal is only evidence, and a
/// single one is not significant in the risk score (RiskScorer): suffix evidence counts only from several different files.
/// </summary>
public sealed class SuffixDetector(DetectionSettings settings) : IFileChangeDetector
{
    private readonly HashSet<string> _suspiciousSuffixes = new(settings.SuspiciousSuffixes, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DetectionSignal> Inspect(FileChange change)
    {
        if (change.Type is not (ChangeType.Created or ChangeType.Renamed))
        {
            return [];
        }

        var suffix = SuffixOf(change.Path);
        var matchedRules = default(SuffixRules);
        string? oldSuffix = null;

        if (suffix.Length > 0 && _suspiciousSuffixes.Contains(suffix))
        {
            matchedRules |= SuffixRules.OnSuspiciousList;
        }

        if (change.Type == ChangeType.Renamed && change.OldPath is not null && change.Baseline is not null)
        {
            oldSuffix = SuffixOf(change.OldPath);

            if (!string.Equals(oldSuffix, suffix, StringComparison.OrdinalIgnoreCase))
            {
                matchedRules |= SuffixRules.ChangedOnRename;
            }
        }

        return matchedRules == default
            ? []
            : [new SuspiciousSuffixSignal(change.Path, change.DetectedAt, suffix, oldSuffix, matchedRules, change.OldPath)];
    }

    /// <summary>
    /// The last suffix of the file name, with its dot (".locked" for "report.docx.locked"), or an empty text when there is none.
    /// .NET calls this the "extension" (Path.GetExtension); everywhere else FileGuard says "suffix".
    /// </summary>
    private static string SuffixOf(string path) => Path.GetExtension(path);
}
