namespace FileGuard.Core.Settings;

/// <summary>
/// The share of the risk score that each type of evidence can add, as a percentage. An indicator that is fully present adds its whole weight;
/// one that is only partly present (for example entropy on 2 of the 5 files it needs) adds a share of it. The five weights must add up to
/// exactly 100 (SettingsValidator checks it), so the score reads as a percentage. A weight of 0 switches that type of evidence off.
/// The default is an equal 20 for each type, which is where the tuning starts: the user is expected to change the weights to suit the kind of
/// directory that is monitored (see appsettings.json). The numbers are FileGuard's own starting point, not research-backed values (see RiskSettings).
/// </summary>
public class RiskWeights
{
    /// <summary>
    /// A rate-of-activity signal in the window adds this whole weight.
    /// </summary>
    public int ChangeRate { get; set; } = 20;

    public int EntropyIncrease { get; set; } = 20;

    public int SuspiciousSuffix { get; set; } = 20;

    public int RansomNote { get; set; } = 20;

    public int Canary { get; set; } = 20;
}
