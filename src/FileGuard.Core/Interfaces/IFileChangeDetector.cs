using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract of a file-characteristics detector: look at one verified file change and report any evidence of ransomware-like behaviour in it.
/// Inspect is a pure question. It uses only the change it is given (the fingerprint read just now and the approved baseline entry,
/// both already inside it) and the detector's own settings; it reads no file, changes no state, logs nothing and does not look at
/// what other detectors found. It returns no signals (the usual case), or one or more. FileChangeAnalyzer runs every registered
/// detector on every change, so adding a detector means one class, one registration, one signal type and, later, one weight in the risk score.
/// </summary>
public interface IFileChangeDetector
{
    /// <summary>
    /// Returns the signals this detector finds in the change, or an empty list when the change shows nothing of its type.
    /// </summary>
    IReadOnlyList<DetectionSignal> Inspect(FileChange change);
}
