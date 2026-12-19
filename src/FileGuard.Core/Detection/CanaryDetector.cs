using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Core.Detection;

/// <summary>
/// The detector for the decoy files. It asks one question about a change: does it concern a file that the baseline flags as a canary?
/// If so, it reports it, whatever the change is (modified, deleted, renamed, or the path filled again with different content),
/// because nothing legitimate ever has a reason to touch a canary.
/// It needs no settings and no knowledge of how canaries are created: the baseline entry that the change carries already says
/// whether the file is a canary. For a rename that entry is the one of the old path, so a canary that is encrypted and renamed is recognised,
/// and the same rename also gives a suffix signal for the new name. A canary that was put back with exactly its original content
/// (a restore) is not a change at all, so it never reaches the detector.
/// Like every detector it only reports evidence; what a canary signal means for the risk is decided by the risk score of a later week.
/// </summary>
public sealed class CanaryDetector : IFileChangeDetector
{
    public IReadOnlyList<DetectionSignal> Inspect(FileChange change) =>
        change.Baseline is { IsCanary: true }
            ? [new CanarySignal(change.Path, change.DetectedAt, change.Type, change.OldPath)]
            : [];
}
