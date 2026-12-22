using FileGuard.Core.Models;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The result of one experiment: what the simulator really did (its action log, the ground truth) and what FileGuard told the user
/// (its alerts). The numbers below are only measurements for the evaluation; nothing here says what FileGuard ought to have done.
/// </summary>
internal sealed record Outcome(string Scenario, string Types, IReadOnlyList<Alert> Alerts, IReadOnlyList<SimulatedAction> Actions)
{
    public Alert? First => Alerts.FirstOrDefault();

    public Severity? Highest => Alerts.Count == 0 ? null : Alerts.Max(a => a.Severity);

    public int HighestScore => Alerts.Count == 0 ? 0 : Alerts.Max(a => a.Assessment.Score);

    public IReadOnlyList<IndicatorType> Indicators => [.. Alerts.SelectMany(a => a.Assessment.Indicators).Select(i => i.Type).Distinct().Order()];

    /// <summary>
    /// How many different files the simulator had overwritten or renamed.
    /// </summary>
    public int FilesHit => FilesHitUpTo(DateTimeOffset.MaxValue);

    /// <summary>
    /// How many different files had been overwritten or renamed up to a time, for example the time of the first alert. A file that was
    /// overwritten and then renamed counts once: a rename gives the file the same identity under its new name.
    /// </summary>
    public int FilesHitUpTo(DateTimeOffset time)
    {
        var identities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var hit = new HashSet<int>();

        foreach (var action in Actions.Where(a => a.TimeUtc <= time && a.Action is "Overwritten" or "Renamed"))
        {
            if (!identities.TryGetValue(action.Path, out var id))
            {
                id = identities.Count + 1;
                identities[action.Path] = id;
            }

            hit.Add(id);

            if (action.NewPath is not null)
            {
                identities[action.NewPath] = id;
            }
        }

        return hit.Count;
    }
}
