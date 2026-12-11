namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>The Qini curve (incremental conversions per contact) and the cumulative uplift curve of an evaluation.</summary>
public sealed record EvaluationCurvesView(EvaluationCurveView Qini, EvaluationCurveView Uplift);
