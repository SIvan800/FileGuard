namespace FileGuard.Core.Models;

/// <summary>
/// The common shape of the evidence that a detector produces about a file change: which file it concerns and when it was detected.
/// A signal says "this looks like something ransomware does". It never says "an attack is happening": that judgment needs several signals
/// together and belongs to the risk score (RiskScorer). Each type of evidence is its own record (EntropyIncreaseSignal,
/// SuspiciousSuffixSignal, RansomNoteSignal, CanarySignal) so the scoring can recognise the type and count it as its own indicator.
/// It is an abstract record and not an interface because every signal shares the same data (the path and the time), which is written once
/// here, and records compare by value.
/// A requirement for the risk score: several signals can concern the same file (an encrypted file that is renamed gives an entropy signal
/// and a suffix signal, and the later changes of a file give further signals). The score counts the distinct affected files,
/// not the signals. Path is where the file is after the change; OldPath is where it was before when the change was a rename (otherwise null),
/// which is what lets the score see that "a.docx" and "a.docx.locked" are the same file.
/// </summary>
public abstract record DetectionSignal(string Path, DateTimeOffset DetectedAt, string? OldPath = null);
