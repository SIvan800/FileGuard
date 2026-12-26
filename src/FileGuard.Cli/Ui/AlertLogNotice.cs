namespace FileGuard.Cli.Ui;

/// <summary>
/// The reminder that every alert is also written to a file for investigation: alerts.jsonl, in the baseline directory. It names the file and the
/// directory but not the full path, to keep the line short; the baseline directory is already shown with the baseline summary.
/// It is shown twice, once when FileGuard is ready (StartupRunner) and once when it stops (Program.cs), because a user who closes the window
/// instead of stopping FileGuard never sees the second one.
/// </summary>
public static class AlertLogNotice
{
    /// <summary>
    /// Writes the reminder in pink.
    /// </summary>
    public static void Write(TextWriter output)
    {
        output.WriteLine(ConsoleColors.Pink("Every alert is also recorded for later investigation in the baseline directory, under the name alerts.jsonl"));
    }
}
