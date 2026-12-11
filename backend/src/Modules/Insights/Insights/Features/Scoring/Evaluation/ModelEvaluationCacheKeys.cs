namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>Cache key of a model evaluation. Models are shared by every organization, so the key names the version only.</summary>
public static class ModelEvaluationCacheKeys
{
    private const string Prefix = "insights:model-evaluation";

    public static string For(string version) => string.Join(':', Prefix, version);
}
