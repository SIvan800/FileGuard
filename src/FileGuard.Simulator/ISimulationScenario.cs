namespace FileGuard.Simulator;

/// <summary>
/// One behaviour the simulator can act out: a ransomware-like behaviour that FileGuard should notice, or the activity of an ordinary user
/// that FileGuard should leave alone. A scenario changes files only through <see cref="SimulationContext.Files"/>, which enforces the sandbox rules.
/// </summary>
public interface ISimulationScenario
{
    /// <summary>
    /// The name used on the command line, for example "full-encryption".
    /// </summary>
    string Name { get; }

    string Description { get; }

    /// <summary>
    /// True for the scenarios that act like an ordinary user, whose purpose is to check that FileGuard does not raise a false alarm.
    /// </summary>
    bool IsLegitimate { get; }

    Task RunAsync(SimulationContext context);
}
