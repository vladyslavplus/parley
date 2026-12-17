namespace Parley.Insights.Persistence;

/// <summary>Schema, table, index and extension names of the insights module. Mappings and migrations read the same values.</summary>
public static class InsightsSchemaNames
{
    public const string Schema = "insights";

    public const string VectorExtension = "vector";

    public const string DailyRunsTable = "daily_runs";

    public const string RfmSnapshotsTable = "rfm_snapshots";

    public const string PriorityItemsTable = "priority_items";

    public const string MlSettingsTable = "ml_settings";

    public const string ModelVersionsTable = "model_versions";

    public const string ScoringRunsTable = "scoring_runs";

    public const string ScoresTable = "scores";

    public const string LatestScoresTable = "latest_scores";
    public const string DataRefreshRequestsTable = "data_refresh_requests";
    public const string ClvRefitRunsTable = "clv_refit_runs";

    public const string DailyRunDayIndex = "ux_daily_runs_organization_id_as_of";

    public const string RfmSnapshotContactDayIndex = "ux_rfm_snapshots_organization_id_contact_id_as_of";

    public const string RfmSnapshotDaySegmentIndex = "ix_rfm_snapshots_organization_id_as_of_segment";

    public const string PriorityItemContactDayIndex = "ux_priority_items_organization_id_as_of_contact_id";

    public const string PriorityItemOwnerDayIndex = "ix_priority_items_organization_id_as_of_owner_user_id";

    public const string MlSettingOrganizationIndex = "ux_ml_settings_organization_id";

    public const string ModelVersionNameIndex = "ux_model_versions_model_name_version";

    /// <summary>Visible models of an organization and kind: platform rows (null organization) and the organization's own.</summary>
    public const string ModelVersionOrganizationIndex = "ix_model_versions_org_name_available";

    public const string ScoreRunContactKindIndex = "ux_scores_scoring_run_id_contact_id_score_kind";

    /// <summary>One active (queued or running) scoring run per organization and kind.</summary>
    public const string ScoringRunActiveIndex = "ux_scoring_runs_organization_id_kind_active";

    /// <summary>Latest completed run of a kind.</summary>
    public const string ScoringRunLatestIndex = "ix_scoring_runs_organization_id_kind_status_finished_at";

    /// <summary>One active (queued or running) CLV refit run per organization.</summary>
    public const string ClvRefitRunActiveIndex = "ux_clv_refit_runs_active_org";

    /// <summary>Latest CLV refit run of an organization, newest first.</summary>
    public const string ClvRefitRunLatestIndex = "ix_clv_refit_runs_organization_id_created_at";
}
