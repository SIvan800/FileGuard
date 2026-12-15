namespace FileGuard.Core.Models;

/// <summary>
/// The common shape of the evidence that a detector produces about a file change: which file it concerns and when it was detected.
/// A signal says "this looks like something ransomware does". It never says "an attack is happening": that judgment needs several signals
/// together and belongs to the risk score of a later week. Each type of evidence is its own record (EntropyIncreaseSignal,
/// SuspiciousSuffixSignal, RansomNoteSignal) so the scoring can recognise the type and give it its own weight.
/// It is an abstract record and not an interface because every signal shares the same data (the path and the time), which is written once
/// here, and records compare by value.
/// A requirement for the risk score: several signals can concern the same file (an encrypted file that is renamed gives an entropy signal
/// and a suffix signal, and the later changes of a file give further signals). The score must count the distinct affected files,
/// not the signals. Note that a signal carries only the path the file has after the change, so the scorer will need the old path of
/// a rename as well to recognise it as the same file.
/// </summary>
public abstract record DetectionSignal(string Path, DateTimeOffset DetectedAt);
