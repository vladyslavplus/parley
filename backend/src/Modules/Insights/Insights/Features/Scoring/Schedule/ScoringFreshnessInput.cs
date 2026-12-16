using Parley.Insights.Options;

namespace Parley.Insights.Features.Scoring.Schedule;

/// <summary>Everything the freshness and due-ness rules read for one organization and scoring kind.</summary>
public sealed record ScoringFreshnessInput(
    bool MlEnabled,
    string? EffectiveModelVersion,
    Guid? ActiveRunId,
    ScoringRunSnapshot? LastCompletedRun,
    DateTime? LastFailedFinishedAt,
    DateTime? OrdersChangedAt,
    DateTimeOffset Now,
    string TimeZoneId,
    InsightsScoringScheduleOptions Schedule);
