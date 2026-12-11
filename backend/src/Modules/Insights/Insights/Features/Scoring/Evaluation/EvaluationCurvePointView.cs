namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>One point of an evaluation curve at a targeted share of contacts. <c>Perfect</c> is null when unknown.</summary>
public sealed record EvaluationCurvePointView(double Share, double Model, double Random, double? Perfect);
