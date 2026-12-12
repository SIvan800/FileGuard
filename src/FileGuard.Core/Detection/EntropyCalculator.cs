namespace FileGuard.Core.Detection;

/// <summary>
/// Measures how random a file's content looks, on a scale from 0 to 8 bits per byte.
/// Ordinary documents score low; encrypted or compressed data scores close to 8.
/// Entropy is one of the main ransomware indicators, because encrypting a file makes its content look random.
/// It works only on a count of how often each byte value occurs, so it never touches a file itself.
/// </summary>
public static class EntropyCalculator
{
    /// <summary>
    /// Calculates the entropy from a table that says how many times each of the 256 byte values occurred.
    /// </summary>
    public static double Calculate(ReadOnlySpan<long> byteCounts)
    {
        long total = 0;
        foreach (var count in byteCounts)
        {
            total += count;
        }

        if (total == 0)
        {
            return 0;
        }

        double entropy = 0;
        foreach (var count in byteCounts)
        {
            if (count == 0)
            {
                continue;
            }

            var probability = (double)count / total;
            entropy -= probability * Math.Log2(probability);
        }

        return entropy;
    }
}
