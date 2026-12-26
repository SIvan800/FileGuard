using System.Runtime.InteropServices;

namespace FileGuard.Cli.Ui;

/// <summary>
/// The colours of the console text: the pink that FileGuard's own messages (the welcome banner, the canary notice, the "all set" line) are written in, so they stand out
/// from the alerts and warnings. Colour is added only when Program.cs has called EnableIfSupported and the console can show it:
/// it stays off when the output is redirected to a file or a pipe, when the NO_COLOR environment variable is set (the common way to ask
/// for plain text), and in tests, so a captured text never contains escape codes. On Windows the console must first be switched to
/// understand ANSI colour codes, which EnableIfSupported does; if that fails, the text is simply written without colour.
/// </summary>
public static class ConsoleColors
{
    private const string PinkCode = "\u001b[38;2;255;105;180m";
    private const string YellowCode = "\u001b[33m";
    private const string RedCode = "\u001b[31m";
    private const string ResetCode = "\u001b[0m";

    private const int StandardOutputHandle = -11;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    /// <summary>
    /// True when Pink adds colour codes. False until EnableIfSupported succeeds.
    /// </summary>
    public static bool Enabled { get; private set; }

    /// <summary>
    /// Turns colour on if the console supports it. Called once at startup.
    /// </summary>
    public static void EnableIfSupported()
    {
        if (Console.IsOutputRedirected || Environment.GetEnvironmentVariable("NO_COLOR") is not null)
        {
            return;
        }

        Enabled = !OperatingSystem.IsWindows() || TryEnableWindowsAnsi();
    }

    /// <summary>
    /// The text in pink when colour is on, otherwise the text unchanged. Empty text is returned as it is.
    /// </summary>
    public static string Pink(string text) =>
        Enabled && text.Length > 0 ? $"{PinkCode}{text}{ResetCode}" : text;

    /// <summary>
    /// The text in yellow (warnings) when colour is on, otherwise unchanged.
    /// </summary>
    public static string Yellow(string text) => Enabled && text.Length > 0 ? $"{YellowCode}{text}{ResetCode}" : text;

    /// <summary>
    /// The text in red (errors) when colour is on, otherwise unchanged.
    /// </summary>
    public static string Red(string text) => Enabled && text.Length > 0 ? $"{RedCode}{text}{ResetCode}" : text;

    private static bool TryEnableWindowsAnsi()
    {
        try
        {
            var handle = GetStdHandle(StandardOutputHandle);
            return GetConsoleMode(handle, out var mode)
                && SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetConsoleMode(IntPtr handle, out uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleMode(IntPtr handle, uint mode);
}
