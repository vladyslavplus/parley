using Parley.Insights.Features.Scoring.Client;

namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>Maps the service's evaluation body to the view the API returns.</summary>
public static class ModelEvaluationMapper
{
    public static ModelEvaluationView ToView(ModelEvaluationResponse response) => new(
        response.ModelVersion,
        response.Learner,
        response.Split,
        response.Rows,
        response.DataKind,
        response.Scenario,
        response.Metrics.Select(metric => new EvaluationMetricView(metric.Key, metric.Value, metric.CiLow, metric.CiHigh)).ToList(),
        new EvaluationCurvesView(ToView(response.Curves.Qini), ToView(response.Curves.Uplift)),
        response.Deciles
            .Select(decile => new EvaluationDecileView(
                decile.Decile,
                decile.Rows,
                decile.PredictedUplift,
                decile.TrueUplift,
                decile.ObservedUplift,
                decile.CiLow,
                decile.CiHigh))
            .ToList());

    private static EvaluationCurveView ToView(EvaluationCurveResponse curve) => new(
        curve.Points.Select(point => new EvaluationCurvePointView(point.Share, point.Model, point.Random, point.Perfect)).ToList());
}
