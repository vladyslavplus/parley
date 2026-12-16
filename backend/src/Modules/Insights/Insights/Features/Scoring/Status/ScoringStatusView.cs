namespace Parley.Insights.Features.Scoring.Status;

/// <summary>Operational freshness of both scoring kinds, the schedule settings and the latest order change instant.</summary>
public sealed record ScoringStatusView(
    bool MlEnabled,
    bool ScheduleEnabled,
    int DailyRunLocalHour,
    DateTime? OrdersChangedAt,
    ScoringKindStatusView Uplift,
    ScoringKindStatusView Clv);
