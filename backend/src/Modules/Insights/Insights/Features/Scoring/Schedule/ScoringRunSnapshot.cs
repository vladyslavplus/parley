namespace Parley.Insights.Features.Scoring.Schedule;

/// <summary>The fields of one finished or completed scoring run that freshness and due-ness need.</summary>
public sealed record ScoringRunSnapshot(string ModelVersion, DateTime StartedAt, DateTime? FinishedAt, int ContactsScored);
