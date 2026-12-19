namespace FileGuard.Core.Settings;

/// <summary>
/// The scores at which an alert gets each severity: from Info up to (but not including) Warning, from Warning up to Critical, and from
/// Critical upwards. A score below Info gives no alert. EVERY NUMBER HERE IS A FILEGUARD PLACEHOLDER, NOT A RESEARCH-BACKED VALUE (see RiskSettings).
/// </summary>
public class RiskThresholds
{
    public int Info { get; set; } = 15;

    public int Warning { get; set; } = 35;

    public int Critical { get; set; } = 60;
}
