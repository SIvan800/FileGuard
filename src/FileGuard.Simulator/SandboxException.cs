namespace FileGuard.Simulator;

/// <summary>
/// Thrown when the simulator refuses to do something because it would leave the sandbox: an unsafe directory, a file the simulator did not
/// create, a path outside the test files directory, or a directory link that points somewhere else. The message says what was refused and why.
/// </summary>
public sealed class SandboxException(string message) : Exception(message);
