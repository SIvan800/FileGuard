using System.Security.Cryptography;

namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// Simulated partial encryption: only a share of each file is overwritten with random bytes, either the first part of the file or blocks
/// spread evenly through it. Ransomware does this to be faster and to look less random, and it is the hardest case for the entropy
/// indicator: the file's entropy rises only in proportion to the share that was overwritten.
/// </summary>
public sealed class PartialEncryptionScenario : ISimulationScenario
{
    private const int BlockSize = 1024;
    private const double DefaultPortion = 0.5;

    public string Name => "partial-encryption";

    public string Description => "Overwrites only a share of each file (--portion, default 0.5) with random bytes, from the start of the file or in blocks spread through it (--mode head|intermittent).";

    public bool IsLegitimate => false;

    public async Task RunAsync(SimulationContext context)
    {
        var portion = context.Options.Portion ?? DefaultPortion;
        if (portion is < 0 or > 1)
        {
            throw new ArgumentException("The portion must be between 0 and 1.");
        }

        var mode = context.Options.Mode ?? PartialMode.Head;

        foreach (var path in context.SelectTargets())
        {
            var content = context.Files.ReadAll(path);
            context.DropNoteIn(Path.GetDirectoryName(path)!);

            if (mode == PartialMode.Head)
            {
                var length = (int)(content.Length * portion);
                RandomNumberGenerator.Fill(content.AsSpan(0, length));
            }
            else
            {
                // Block b is overwritten when the running total of the portion crosses a whole number, which spreads the blocks evenly.
                var blocks = (content.Length + BlockSize - 1) / BlockSize;
                for (var block = 0; block < blocks; block++)
                {
                    if (Math.Floor((block + 1) * portion) > Math.Floor(block * portion))
                    {
                        var start = block * BlockSize;
                        RandomNumberGenerator.Fill(content.AsSpan(start, Math.Min(BlockSize, content.Length - start)));
                    }
                }
            }

            context.Files.Overwrite(path, content);

            if (context.Options.Suffix is { } suffix)
            {
                context.Files.Rename(path, path + suffix);
            }

            await context.PauseAsync(TimeSpan.Zero);
        }
    }
}
