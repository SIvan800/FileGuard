using FileGuard.Cli.Ui;
using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;
using Microsoft.Extensions.Hosting;

namespace FileGuard.Cli.Hosting;

/// <summary>
/// Lets the user ask "what is the risk score right now?" while FileGuard runs: pressing S prints the current score and the evidence
/// behind it (StatusReport). It is a background loop that checks the keyboard a few times a second, and it does nothing when the input is not a
/// real console (redirected input, a service). It asks RiskEvaluator for a Snapshot, which counts the window back from the present moment,
/// so the score has already fallen when its evidence has aged out, even though no new signal has arrived. Program.cs registers it, not
/// AddFileGuard, so the tests that build the monitoring pipeline never listen to a keyboard.
/// </summary>
public sealed class StatusKeyListener(RiskEvaluator evaluator, RiskSettings risk, TimeProvider timeProvider) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Console.IsInputRedirected)
        {
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (Console.KeyAvailable)
                {
                    if (Console.ReadKey(intercept: true).Key == ConsoleKey.S)
                    {
                        Show();
                    }
                }

                await Task.Delay(PollInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // FileGuard is stopping.
        }
        catch (InvalidOperationException)
        {
            // The console has no keyboard to read (for example the input was closed); the S key is simply not available.
        }
    }

    private void Show()
    {
        var assessment = evaluator.Snapshot(timeProvider.GetUtcNow());
        var text = StatusReport.Format(assessment, risk.Window);

        lock (Console.Out)
        {
            if (assessment.Severity is { } severity)
            {
                Console.ForegroundColor = AlertFormatter.ColorOf(severity);
            }

            try
            {
                Console.WriteLine(text);
            }
            finally
            {
                Console.ResetColor();
            }
        }
    }
}
