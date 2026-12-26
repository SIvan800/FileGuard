namespace FileGuard.Cli.Ui;

/// <summary>
/// The advice shown when a new baseline has just been created: keep a copy of baseline.json somewhere an attacker cannot reach, and put it back
/// if something looks wrong. FileGuard cannot protect the baseline itself. An attacker with the user's rights can delete baseline.json, attack,
/// and put a different baseline in its place, and FileGuard would trust it. A copy kept elsewhere is the only way to notice that.
/// StartupRunner shows it right after creating the baseline; it is not repeated at every start.
/// </summary>
public static class BaselineAdvice
{
    /// <summary>
    /// Writes the advice, naming the baseline file the user should copy.
    /// </summary>
    public static void Write(string baselineLocation, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink("We strongly recommend: copy the baseline to a safe place now."));
        output.WriteLine(ConsoleColors.Pink($"  File: {baselineLocation}"));
        output.WriteLine(ConsoleColors.Pink("  Someone who can write to it (for example malware running as you) could delete it and put another one in its place, and FileGuard could not tell."));
        output.WriteLine(ConsoleColors.Pink("  Keep the copy where that cannot happen: a removable drive, another computer or read-only storage. A copy on the same disk can be deleted too."));
        output.WriteLine(ConsoleColors.Pink("  If something looks wrong, stop FileGuard, put the safe copy back in place of baseline.json and start FileGuard again."));
        output.WriteLine(ConsoleColors.Pink("  The scan at startup then reports every difference between the files now and the safe baseline."));
        output.WriteLine(ConsoleColors.Pink("  After large changes you made yourself, run FileGuard with --rebaseline and keep a new copy."));
    }
}
