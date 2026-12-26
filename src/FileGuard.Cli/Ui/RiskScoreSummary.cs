using FileGuard.Core.Settings;

namespace FileGuard.Cli.Ui;

/// <summary>
/// Tells the user, at startup, how the risk score is calculated right now: the share of the score that each type of evidence can add
/// (the weights), the scores at which each alert severity starts (the thresholds), and that both can be changed in appsettings.json.
/// The user is supposed to choose the weights to fit the monitored directories, so they must see the active values and know where to change them.
/// StartupRunner shows it once the baseline is ready. It only formats text; it does not validate anything (SettingsValidator does).
/// </summary>
public static class RiskScoreSummary
{
    /// <summary>
    /// Writes the weights, the thresholds and the hint about appsettings.json.
    /// </summary>
    public static void Write(RiskSettings risk, TextWriter output)
    {
        var weights = risk.Weights;
        var thresholds = risk.Thresholds;

        output.WriteLine();
        output.WriteLine("Risk score (0 to 100), calculated from these types of evidence:");
        WriteWeight("Change rate", weights.ChangeRate, output);
        WriteWeight("Entropy increase", weights.EntropyIncrease, output);
        WriteWeight("Suspicious suffix", weights.SuspiciousSuffix, output);
        WriteWeight("Ransom-note name", weights.RansomNote, output);
        WriteWeight("Canary files", weights.Canary, output);
        output.WriteLine($"Alerts start at a score of: Info {thresholds.Info}, Warning {thresholds.Warning}, Critical {thresholds.Critical}.");
        output.WriteLine("Every directory behaves differently. To change the weights or the thresholds to suit yours, edit \"Risk\" in appsettings.json (the weights must add up to 100).");
    }

    private static void WriteWeight(string name, int weight, TextWriter output)
    {
        output.WriteLine($"  {name,-18}: {weight}%{(weight == 0 ? " (off)" : string.Empty)}");
    }
}
