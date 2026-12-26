using FileGuard.Core.Models;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The short wait that keeps a normal "save" from looking like ransomware. Programs such as Word save safely: they rename the document
/// to a temporary name (report.docx becomes ~WRL0002.tmp), write the new version, give it the original name a moment later, and delete
/// the temporary file. For that moment SuffixDetector sees a known file whose suffix changed, which on its own is weak evidence.
/// FileChangeAnalyzer hands such a signal to this class instead of publishing it. After the grace period (Detection:RenameGracePeriod)
/// the class looks at the original path: if a file is there again, the rename was a save and the signal is dropped; if it is still empty,
/// the file really was renamed away and the signal is logged and published as usual.
/// Only a signal that rests on the suffix change alone is held. A signal for a suffix on the suspicious list (.wncry, .locky and so on) is
/// published at once, whatever happens to the original name. Ransomware that renames a file away and writes encrypted data back under the
/// original name is not hidden by this: the entropy detector reports that content separately.
/// </summary>
public sealed class SuffixRenameGrace(
    ChangeTracker tracker,
    SignalQueue signals,
    DetectionSettings settings,
    TimeProvider timeProvider,
    ILogger<SuffixRenameGrace> logger)
{
    /// <summary>
    /// True when the signal is a rename-only suffix change that this class will decide on later (the caller must then not log or publish it).
    /// False when the signal does not qualify and the caller handles it as usual.
    /// </summary>
    public bool TryHold(SuspiciousSuffixSignal signal, string description, CancellationToken cancellationToken)
    {
        if (settings.RenameGracePeriod <= TimeSpan.Zero
            || signal.MatchedRules != SuffixRules.ChangedOnRename
            || signal.OldPath is null)
        {
            return false;
        }

        _ = DecideAfterWaitAsync(signal, description, cancellationToken);
        return true;
    }

    private async Task DecideAfterWaitAsync(SuspiciousSuffixSignal signal, string description, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(settings.RenameGracePeriod, timeProvider, cancellationToken);

            if (tracker.IsPresent(signal.OldPath!))
            {
                logger.LogDebug("Ignored a suffix change that was part of a save: {Description}", description);
                return;
            }

            logger.LogWarning("{Description}", description);
            signals.Publish(signal);
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping; the held signal is dropped with everything else that was in flight.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Deciding on the suffix change of {Path} failed.", signal.Path);
        }
    }
}
