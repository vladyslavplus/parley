namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>
/// The quality report of a trained uplift model, measured on a held-out split of semi-synthetic data, as the scoring service
/// holds it. Fetched on request and cached briefly; never stored in the database.
/// </summary>
public sealed record ModelEvaluationView(
    string ModelVersion,
    string Learner,
    string Split,
    int Rows,
    string DataKind,
    string Scenario,
    IReadOnlyList<EvaluationMetricView> Metrics,
    EvaluationCurvesView Curves,
    IReadOnlyList<EvaluationDecileView> Deciles);
