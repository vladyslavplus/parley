namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>One metric of a model evaluation, keyed from a closed set the UI names. The bounds are null when not computed.</summary>
public sealed record EvaluationMetricView(string Key, double? Value, double? CiLow, double? CiHigh);
