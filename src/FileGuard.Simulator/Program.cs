using FileGuard.Simulator;

// The entry point of the simulator. See SimulatorCli for the commands. Ctrl+C stops a running scenario cleanly.

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

return await SimulatorCli.RunAsync(args, Console.Out, cancellation.Token);
