using System.Security.Cryptography;

namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// Simulated full encryption: each file is overwritten with random bytes of the same length, which has the entropy of encrypted data
/// (close to 8 bits per byte) without any real cryptography, so there is no key to lose. If the user gave a suffix, each file is also renamed
/// by adding it (report.txt becomes report.txt.locked), which is what many ransomware families do.
/// The same behaviour is offered twice, as "full-encryption" (as fast as the disk allows) and as "slow-encryption" (one file every half
/// minute by default), because the difference is only the pace, and the pace is what a slow attack uses to stay under a time window.
/// </summary>
public sealed class EncryptionScenario(string name, string description, int? defaultFiles, TimeSpan defaultDelay) : ISimulationScenario
{
    public string Name { get; } = name;

    public string Description { get; } = description;

    public bool IsLegitimate => false;

    public async Task RunAsync(SimulationContext context)
    {
        foreach (var path in context.SelectTargets(defaultFiles))
        {
            var length = context.Files.ReadAll(path).Length;
            context.DropNoteIn(Path.GetDirectoryName(path)!);

            context.Files.Overwrite(path, RandomNumberGenerator.GetBytes(length));

            if (context.Options.Suffix is { } suffix)
            {
                context.Files.Rename(path, path + suffix);
            }

            await context.PauseAsync(defaultDelay);
        }
    }
}
