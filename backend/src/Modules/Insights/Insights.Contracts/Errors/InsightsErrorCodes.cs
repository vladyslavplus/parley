namespace Parley.Insights.Contracts.Errors;

/// <summary>Stable error codes of the insights module. Each code has a localized text in the shared resources.</summary>
public static class InsightsErrorCodes
{
    public const string MlSettingsVersionConflict = "insights.ml_settings.version_conflict";

    /// <summary>The uplift or CLV model named in the ML settings is not in the model registry as an available model of that kind.</summary>
    public const string MlSettingsModelUnknown = "insights.ml_settings.model_unknown";

    /// <summary>The contact cost in the ML settings is negative, above the allowed maximum, or has more than two decimals.</summary>
    public const string MlSettingsContactCostInvalid = "insights.ml_settings.contact_cost_invalid";

    /// <summary>The default conversion value in the ML settings is not positive, above the allowed maximum, or has more than two decimals.</summary>
    public const string MlSettingsConversionValueInvalid = "insights.ml_settings.conversion_value_invalid";

    /// <summary>The ML switch of the organization is off: no scoring run can start.</summary>
    public const string ScoringMlDisabled = "insights.scoring.ml_disabled";

    /// <summary>A scoring run of the organization is still running.</summary>
    public const string ScoringRunInProgress = "insights.scoring.run_in_progress";

    /// <summary>The requested score kind is not one the scoring run supports.</summary>
    public const string ScoringKindUnknown = "insights.scoring.kind_unknown";

    /// <summary>No scoring run with the requested identifier.</summary>
    public const string ScoringRunNotFound = "insights.scoring.run_not_found";

    /// <summary>The scoring service is off, unreachable, unhealthy or its circuit is open. The run fails; scores stay as they were.</summary>
    public const string ScoringServiceUnavailable = "insights.scoring.service_unavailable";

    /// <summary>The scoring service refused the request for a reason the integration cannot fix at run time.</summary>
    public const string ScoringServiceRejected = "insights.scoring.service_rejected";

    /// <summary>The model to score with is not available in the service registry.</summary>
    public const string ScoringModelUnavailable = "insights.scoring.model_unavailable";

    /// <summary>The service scored with a model or feature schema other than the one the run asked for.</summary>
    public const string ScoringModelMismatch = "insights.scoring.model_mismatch";

    /// <summary>The scoring service has no evaluation for the model version: the version is unknown or the model has no evaluation report.</summary>
    public const string ScoringEvaluationNotFound = "insights.scoring.evaluation_not_found";

    /// <summary>The service rejected more items than the configured share allows. The run fails.</summary>
    public const string ScoringTooManyRejected = "insights.scoring.too_many_rejected";

    /// <summary>The run failed for a reason outside the scoring service. Scores stay as they were.</summary>
    public const string ScoringRunFailed = "insights.scoring.run_failed";

    /// <summary>The run stayed queued or running past the stale window, so the sweep failed it. Its scores were removed.</summary>
    public const string ScoringRunAbandoned = "insights.scoring.run_abandoned";

    /// <summary>The run was cancelled before it finished. The run fails; scores stay as they were.</summary>
    public const string ScoringCancelled = "insights.scoring.cancelled";

    /// <summary>ML scoring is off for the organization, so a CLV refit cannot start.</summary>
    public const string ClvRefitMlDisabled = "insights.clv_refit.ml_disabled";

    /// <summary>A CLV refit of the organization is already queued or running.</summary>
    public const string ClvRefitAlreadyRunning = "insights.clv_refit.already_running";

    /// <summary>The organization has too few customers or repeat customers to fit a CLV model.</summary>
    public const string ClvRefitInsufficientData = "insights.clv_refit.insufficient_data";

    /// <summary>The organization has more customers than one refit may send to the scoring service.</summary>
    public const string ClvRefitTooManyCustomers = "insights.clv_refit.too_many_customers";

    /// <summary>No CLV refit run with the requested identifier.</summary>
    public const string ClvRefitNotFound = "insights.clv_refit.not_found";

    /// <summary>The CLV refit failed for an unexpected reason or the service returned an unusable model.</summary>
    public const string ClvRefitFailed = "insights.clv_refit.failed";

    /// <summary>The CLV refit stayed queued or running past the stale window, so the sweep failed it.</summary>
    public const string ClvRefitStale = "insights.clv_refit.stale";

    /// <summary>The CLV fit did not converge reliably; no model was registered.</summary>
    public const string ClvRefitConvergenceFailed = "insights.clv_refit.convergence_failed";
}
