using FileGuard.Core.Interfaces;
using FileGuard.Core.Models;

namespace FileGuard.Cli.Ui;

/// <summary>
/// The alert output the user sees: it writes each alert to the console as a block that is colored by severity (cyan, yellow, red),
/// formatted by AlertFormatter. It writes the whole block in one go so the lines of an alert stay together. The console color is a setting of
/// the whole process, so a log line written by another thread at the very same moment could get the same color; the block is short and the
/// effect is only cosmetic. When the output is not the real console (for example in a test) nothing is colored.
/// This is the only class in FileGuard that decides what an alert looks like on screen; Core never knows that a console exists.
/// </summary>
public sealed class ConsoleAlertSink(TextWriter output, int filesShown) : IAlertSink
{
    public Task PublishAsync(Alert alert, CancellationToken cancellationToken = default)
    {
        var text = AlertFormatter.Format(alert, filesShown);

        lock (output)
        {
            if (ReferenceEquals(output, Console.Out))
            {
                Console.ForegroundColor = AlertFormatter.ColorOf(alert.Severity);
                try
                {
                    output.WriteLine(text);
                }
                finally
                {
                    Console.ResetColor();
                }
            }
            else
            {
                output.WriteLine(text);
            }
        }

        return Task.CompletedTask;
    }
}
