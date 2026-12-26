using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace FileGuard.Cli.Ui;

/// <summary>
/// How a log message looks on the console: the time, the level and the message, for example
/// "19:54:15  WARNING  Suspicious suffix: cute_cat.jpg.wncry (renamed)". The built-in format also prints the name of the class that wrote the message
/// and a number ("FileGuard.Core.Pipeline.FileChangeAnalyzer[0]"), which tells the user nothing and exposes FileGuard's internals, so this
/// formatter leaves them out. Warnings are yellow and errors red, using ConsoleColors, which is off when the output is not a console that can
/// show colour. If a message carries an exception, only its message is added in brackets, never the stack trace.
/// </summary>
public sealed class ConsoleLogFormatter() : ConsoleFormatter(FormatterName)
{
    /// <summary>
    /// The name under which the formatter is registered and selected.
    /// </summary>
    public const string FormatterName = "fileguard";

    public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = logEntry.Formatter(logEntry.State, logEntry.Exception);
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        if (logEntry.Exception is { } exception)
        {
            message += $" ({exception.Message})";
        }

        var (label, paint) = logEntry.LogLevel switch
        {
            LogLevel.Warning => ("WARNING", (Func<string, string>)ConsoleColors.Yellow),
            LogLevel.Error or LogLevel.Critical => ("ERROR  ", ConsoleColors.Red),
            _ => ("INFO   ", text => text),
        };

        textWriter.WriteLine(paint($"{DateTime.Now:HH:mm:ss}  {label}  {message}"));
    }
}
