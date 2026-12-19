namespace FileGuard.Core.Settings;

/// <summary>
/// The most points each type of evidence can add to the risk score. An indicator that is fully present adds its whole weight; one that is
/// only partly present (for example entropy on 2 of the 5 files it needs) adds a share of it. With the placeholders the five weights add up to
/// 100, so the score can be read as a percentage, but nothing requires that: the score never goes above 100.
/// EVERY NUMBER HERE IS A FILEGUARD PLACEHOLDER, NOT A RESEARCH-BACKED VALUE (see RiskSettings).
/// </summary>
public class RiskWeights
{
    /// <summary>
    /// A rate-of-activity signal in the window adds this whole weight.
    /// </summary>
    public int ChangeRate { get; set; } = 20;

    public int EntropyIncrease { get; set; } = 25;

    public int SuspiciousSuffix { get; set; } = 20;

    public int RansomNote { get; set; } = 15;

    public int Canary { get; set; } = 20;
}
