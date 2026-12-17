namespace Parley.Insights.Contracts.Audit;

/// <summary>Action codes of insights audit events. Rows carry the code and the record identifier only.</summary>
public static class InsightsAuditActions
{
    public const string MlSettingsChanged = "insights.ml_settings.changed";

    public const string ClvRefitStarted = "insights.clv_refit.started";
}
