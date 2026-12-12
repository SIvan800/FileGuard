namespace FileGuard.Core.Models;

/// <summary>
/// The identity of a file's content: its SHA-256 hash (as lowercase hex), its size, and its entropy (0 to 8).
/// Two files, or two versions of the same file, with the same hash have identical content, so comparing
/// fingerprints is how FileGuard recognizes that a file has changed. The entropy shows how random the content looks,
/// which is what encrypted data looks like. It is a record (pure data with value equality) and sealed (never extended).
/// </summary>
public sealed record FileFingerprint(string Sha256, long SizeBytes, double Entropy);
