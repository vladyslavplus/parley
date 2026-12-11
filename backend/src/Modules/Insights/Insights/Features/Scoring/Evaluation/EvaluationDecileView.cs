namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>One decile of an evaluation; decile 1 holds the highest predicted uplift. The interval belongs to the observed uplift.</summary>
public sealed record EvaluationDecileView(
    int Decile,
    int Rows,
    double PredictedUplift,
    double? TrueUplift,
    double? ObservedUplift,
    double? CiLow,
    double? CiHigh);
