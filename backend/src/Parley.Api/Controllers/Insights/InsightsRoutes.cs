namespace Parley.Api.Controllers.Insights;

/// <summary>Route templates of the insights endpoints.</summary>
public static class InsightsRoutes
{
    public const string Priority = "insights/priority";

    public const string PrioritySegments = "insights/priority/segments";

    public const string RfmSegments = "insights/rfm/segments";

    public const string MlSettings = "insights/ml-settings";

    public const string ScoringRuns = "insights/scoring-runs";

    public const string ScoringRun = "insights/scoring-runs/{scoringRunId:guid}";

    public const string ScoringStatus = "insights/scoring-status";

    public const string Models = "insights/models";

    public const string ModelEvaluation = "insights/models/{version}/evaluation";

    public const string ModelsSync = "insights/models/sync";

    public const string ContactScores = "contacts/{contactId:guid}/scores";

    public const string ClvRefitReadiness = "insights/clv-refit/readiness";

    public const string ClvRefitRuns = "insights/clv-refit-runs";

    public const string ClvRefitRun = "insights/clv-refit-runs/{runId:guid}";
}
