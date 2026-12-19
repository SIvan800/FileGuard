using System.Globalization;
using FileGuard.Core.Models;
using FileGuard.Core.Settings;

namespace FileGuard.Cli.Ui;

/// <summary>
/// The user-facing report of the baseline, and the main output of the Week 1 demo.
/// It turns a Baseline into a readable summary on the console: what was recorded, how much of it,
/// and, just as important, what FileGuard could not read and is therefore not protected by the baseline.
/// StartupRunner shows it after a baseline is created or loaded.
/// </summary>
public static class BaselineSummary
{
    private const int MaxListedProblems = 20;
    private const int TopSuffixes = 10;
    private const int TopEntropyFiles = 3;

    /// <summary>
    /// Writes the whole summary: the totals, the most common suffixes, the files with the highest entropy,
    /// and the files and directories that could not be read.
    /// </summary>
    public static void Write(Baseline baseline, string location, TextWriter output)
    {
        var entries = baseline.Entries;
        var fingerprinted = entries.Where(e => e.ReadStatus == FileReadStatus.Success).ToList();
        var unreadable = entries.Where(e => e.ReadStatus != FileReadStatus.Success).ToList();

        output.WriteLine();
        output.WriteLine($"Baseline file : {location}");
        output.WriteLine($"Created (UTC) : {baseline.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");

        output.WriteLine();
        output.WriteLine("Monitored directories:");
        foreach (var directory in baseline.MonitoredDirectories)
        {
            var inDirectory = entries.Where(e => DirectoryPaths.IsInside(e.Path, directory)).ToList();
            output.WriteLine($"  {directory}: {inDirectory.Count} files, {FormatSize(inDirectory.Sum(e => e.SizeBytes))}");
        }

        output.WriteLine();
        output.WriteLine($"Files total        : {entries.Count} ({FormatSize(entries.Sum(e => e.SizeBytes))})");
        output.WriteLine($"Fingerprinted      : {fingerprinted.Count}");
        output.WriteLine($"Unreadable files   : {unreadable.Count}");
        output.WriteLine($"Unreadable directories : {baseline.UnreadableDirectories.Count}");
        output.WriteLine($"Canary files       : {entries.Count(e => e.IsCanary)}");

        WriteSuffixes(entries, output);
        WriteHighestEntropy(fingerprinted, output);

        if (unreadable.Count > 0)
        {
            output.WriteLine();
            output.WriteLine($"Files that could not be read ({unreadable.Count}):");
            foreach (var entry in unreadable.Take(MaxListedProblems))
            {
                output.WriteLine($"  {entry.Path} - {Describe(entry.ReadStatus)}");
            }

            WriteMore(unreadable.Count, output);
        }

        if (baseline.UnreadableDirectories.Count > 0)
        {
            output.WriteLine();
            output.WriteLine($"Directories that could not be listed ({baseline.UnreadableDirectories.Count}). Files inside them are NOT in the baseline:");
            foreach (var directory in baseline.UnreadableDirectories.Take(MaxListedProblems))
            {
                output.WriteLine($"  {directory.Path} - {directory.Reason}");
            }

            WriteMore(baseline.UnreadableDirectories.Count, output);
        }
    }

    /// <summary>
    /// Shows which types of files the monitored directories contain, which gives the user a quick check
    /// that the baseline covers what they expect.
    /// </summary>
    private static void WriteSuffixes(IReadOnlyList<BaselineEntry> entries, TextWriter output)
    {
        if (entries.Count == 0)
        {
            return;
        }

        var groups = entries
            .GroupBy(e => e.Suffix.Length == 0 ? "(none)" : e.Suffix)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

        output.WriteLine();
        output.WriteLine("Most common suffixes:");
        foreach (var group in groups.Take(TopSuffixes))
        {
            output.WriteLine($"  {group.Key}: {group.Count()}");
        }
    }

    /// <summary>
    /// Shows the files whose content looks the most random, so the user can see entropy at work:
    /// these are typically compressed or encrypted files.
    /// </summary>
    private static void WriteHighestEntropy(List<BaselineEntry> fingerprinted, TextWriter output)
    {
        if (fingerprinted.Count == 0)
        {
            return;
        }

        output.WriteLine();
        output.WriteLine("Highest entropy (0 to 8 bits per byte; encrypted or compressed data is close to 8):");
        foreach (var entry in fingerprinted.OrderByDescending(e => e.Entropy).Take(TopEntropyFiles))
        {
            output.WriteLine($"  {entry.Entropy!.Value.ToString("0.00", CultureInfo.InvariantCulture)}  {entry.Path}");
        }
    }

    /// <summary>
    /// Keeps long problem lists readable by pointing to baseline.json for the rest.
    /// </summary>
    private static void WriteMore(int total, TextWriter output)
    {
        if (total > MaxListedProblems)
        {
            output.WriteLine($"  ...and {total - MaxListedProblems} more (see baseline.json).");
        }
    }

    private static string Describe(FileReadStatus status) => status switch
    {
        FileReadStatus.Locked => "locked by another program",
        FileReadStatus.AccessDenied => "access denied",
        FileReadStatus.NotFound => "no longer exists",
        _ => "could not be read",
    };

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.0", CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
