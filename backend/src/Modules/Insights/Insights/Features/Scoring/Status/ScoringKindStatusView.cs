namespace Parley.Insights.Features.Scoring.Status;

/// <summary>Operational status and freshness of one scoring kind. Carries no ML probabilities.</summary>
/// <param name="Kind">Scoring kind: <c>uplift</c> or <c>clv</c>.</param>
/// <param name="Freshness">One of the freshness status values.</param>
/// <param name="EffectiveModelVersion">The model version in use now, or null when unavailable.</param>
/// <param name="LastCompletedAt">When the latest completed run of the kind finished.</param>
/// <param name="LastCompletedModelVersion">The model version of the latest completed run.</param>
/// <param name="LastRunStatus">Status of the latest run of the kind.</param>
/// <param name="LastRunId">Identifier of the latest run of the kind.</param>
/// <param name="ActiveRunId">Identifier of the active run of the kind, or null.</param>
/// <param name="ContactsScored">Contacts scored by the latest completed run.</param>
/// <param name="OrdersChangedSinceLastRun">True when orders changed after the latest completed run started, or no run completed yet.</param>
public sealed record ScoringKindStatusView(
    string Kind,
    string Freshness,
    string? EffectiveModelVersion,
    DateTime? LastCompletedAt,
    string? LastCompletedModelVersion,
    string? LastRunStatus,
    Guid? LastRunId,
    Guid? ActiveRunId,
    int? ContactsScored,
    bool OrdersChangedSinceLastRun);
