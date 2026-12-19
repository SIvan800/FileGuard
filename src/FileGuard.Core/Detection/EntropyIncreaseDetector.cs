using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Core.Detection;

/// <summary>
/// The detector for one of the clearest effects of encryption: the content of a file becoming random.
/// It compares the entropy of the file as it is now with the entropy recorded for the same file in the approved baseline, never with
/// an absolute value, because a JPG or a ZIP is naturally high in entropy and would otherwise always look encrypted.
/// Both numbers already exist in the FileChange (the analyzer measured the first when it read the file, and the second was stored when
/// the baseline was created), so the detector reads no file and calculates nothing. The baseline is the original approved entry and not
/// the previous version, so many small changes to a file add up until they cross the limit.
/// For a rename the baseline in the change is the entry of the old path, so a file that is encrypted and renamed is compared with its own past.
/// A file recreated at a path that has a baseline entry is compared too; a file that the baseline never knew is skipped, as are deletions
/// and files too small to measure.
/// Limits worth knowing: ransomware that encrypts only some parts of each file raises the entropy too little, and a file that was already
/// near 8 bits per byte (ZIP, JPG, PDF) has no room to rise, so neither is caught here; other detectors and the later risk score have to
/// cover them.
/// </summary>
public sealed class EntropyIncreaseDetector(DetectionSettings settings) : IFileChangeDetector
{
    private readonly EntropyIncreaseSettings _settings = settings.EntropyIncrease;

    public IReadOnlyList<DetectionSignal> Inspect(FileChange change)
    {
        if (change.Current is not { } current || change.Baseline is not { Entropy: { } baselineEntropy } baseline)
        {
            return [];
        }

        if (current.SizeBytes < _settings.MinimumFileSizeBytes || baseline.SizeBytes < _settings.MinimumFileSizeBytes)
        {
            return [];
        }

        return current.Entropy - baselineEntropy >= _settings.MinimumIncrease
            ? [new EntropyIncreaseSignal(change.Path, change.DetectedAt, baselineEntropy, current.Entropy, change.OldPath)]
            : [];
    }
}
