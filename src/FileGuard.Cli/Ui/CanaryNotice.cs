namespace FileGuard.Cli.Ui;

/// <summary>
/// The short notice shown when FileGuard has just placed canary (decoy) files in the monitored directories: it says that FileGuard added them,
/// where they are, and that touching one raises an alert. Without it a user who finds an unfamiliar notes file might edit or delete it and cause
/// a false alarm. StartupRunner shows it right after placing the canaries, so only when a baseline is created
/// (the first run or --rebaseline), never at an ordinary start.
/// </summary>
public static class CanaryNotice
{
    /// <summary>
    /// Writes the notice, listing every canary file that FileGuard placed or found already in place.
    /// </summary>
    public static void Write(IReadOnlyList<string> canaryPaths, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine(ConsoleColors.Pink("PLEASE NOTE: FileGuard added decoy (\"canary\") files to your monitored directories:"));
        foreach (var path in canaryPaths)
        {
            output.WriteLine(ConsoleColors.Pink($"  {path}"));
        }

        output.WriteLine(ConsoleColors.Pink("Do not touch them: any change to one raises an alert."));
        output.WriteLine();
    }
}
