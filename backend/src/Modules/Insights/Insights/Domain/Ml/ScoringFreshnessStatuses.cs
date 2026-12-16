namespace Parley.Insights.Domain.Ml;

/// <summary>Freshness of the scores of one kind as the status endpoint reports it.</summary>
public static class ScoringFreshnessStatuses
{
    public const string MlDisabled = "ml_disabled";

    public const string NoModel = "no_model";

    public const string Running = "running";

    public const string NeverScored = "never_scored";

    public const string StaleModelChanged = "stale_model_changed";

    public const string StaleOrdersChanged = "stale_orders_changed";

    public const string StaleAge = "stale_age";

    public const string Fresh = "fresh";

    /// <summary>Every freshness status, in the order the evaluator checks them.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        MlDisabled,
        NoModel,
        Running,
        NeverScored,
        StaleModelChanged,
        StaleOrdersChanged,
        StaleAge,
        Fresh,
    ];
}
