namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>An evaluation curve, points ordered by the targeted share from 0 to 1.</summary>
public sealed record EvaluationCurveView(IReadOnlyList<EvaluationCurvePointView> Points);
