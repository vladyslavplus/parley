namespace Parley.Insights.Features.Scoring.Schedule;

/// <summary>Freshness status of one scoring kind and whether the scheduled sweep should queue a run now.</summary>
public sealed record ScoringFreshnessDecision(string Freshness, bool OrdersChangedSinceLastRun, bool IsDueForScheduledRun);
