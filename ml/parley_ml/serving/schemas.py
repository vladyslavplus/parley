"""Request and response models of the scoring contract. These models generate ``ml/contracts``."""

from __future__ import annotations

from typing import Annotated, Any, Final, Literal, get_args
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, field_validator, model_validator

FEATURE_SCHEMA_VERSION: Final = 1
MAX_HORIZON_DAYS: Final = 3_650
SEGMENTS: Final = ("persuadable", "sure_thing", "lost_cause", "do_not_disturb")

# Stable item-level rejection codes (in ``rejected``) and request-level codes (in error bodies).
CODE_INVALID_SUBJECT: Final = "ml.request.invalid_subject_id"
CODE_INVALID_FEATURES: Final = "ml.request.invalid_features"
CODE_DUPLICATE_SUBJECT: Final = "ml.request.duplicate_subject"
CODE_OUTSIDE_DOMAIN: Final = "ml.request.outside_model_domain"
CODE_REQUEST_INVALID: Final = "ml.request.invalid"
CODE_BATCH_TOO_LARGE: Final = "ml.request.batch_too_large"
CODE_AUTH_INVALID_KEY: Final = "ml.auth.invalid_key"
CODE_UNKNOWN_VERSION: Final = "ml.score.unknown_model_version"
CODE_SCHEMA_MISMATCH: Final = "ml.score.feature_schema_mismatch"
CODE_EVALUATION_NOT_FOUND: Final = "ml.evaluation.not_found"
CODE_INTERNAL: Final = "ml.internal.unexpected"
CODE_CLV_FIT_INSUFFICIENT_DATA: Final = "ml.clv_fit.insufficient_data"
CODE_CLV_FIT_CONVERGENCE_FAILED: Final = "ml.clv_fit.convergence_failed"
MIN_BOOTSTRAP_REPLICATES: Final = 10
MAX_BOOTSTRAP_REPLICATES: Final = 200


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


# A float that is never NaN or infinite: undefined values are null in the file.
Finite = Annotated[float, Field(allow_inf_nan=False)]


class ErrorBody(_Strict):
    code: str = Field(description="Stable error code, for example ml.score.unknown_model_version.")
    detail: str = Field(description="Short English detail for logs. The .NET side shows its own localized text.")
    trace_id: str = Field(description="Request id; the same value is returned in the X-Request-Id header.")


class HealthResponse(_Strict):
    status: Literal["ok"]
    models_loaded: int = Field(ge=0, description="Number of models with status available.")


class UpliftSegmentRules(_Strict):
    """Segment thresholds of an uplift artifact, exactly as the manifest holds them."""

    do_not_disturb_uplift_below: float = Field(
        description="Uplift below this value labels a contact do_not_disturb."
    )
    persuadable_uplift_at_least: float = Field(
        description="Uplift at or above this value labels a contact persuadable."
    )
    sure_thing_control_rate_at_least: float = Field(
        description="Control response rate at or above this value labels a contact sure_thing."
    )


UPLIFT_RULE_KEYS: Final[tuple[str, ...]] = tuple(UpliftSegmentRules.model_fields)


class ModelEntry(_Strict):
    model_name: str
    version: str
    kind: str = Field(description="uplift or clv; unknown when the manifest is unreadable.")
    feature_schema_version: int = Field(ge=0)
    provenance: str = Field(description="public_dataset, semi_synthetic, stub, or unknown when the manifest is unreadable.")
    trained_at: str
    metrics: dict[str, Any] = Field(description="Evaluation metrics from the manifest; empty when unavailable.")
    segment_rules: UpliftSegmentRules | None = Field(
        description=(
            "Segment thresholds from the manifest; null for a model without segment rules (clv) and for an "
            "unavailable model."
        )
    )
    learner: str | None = Field(
        description=(
            "Uplift learner named by the manifest, one of the served learner names. Null for clv and for an unreadable "
            "manifest."
        )
    )
    is_default: bool = Field(
        description=(
            "True for exactly one model per kind: the one the service scores with when model_version is omitted."
        )
    )
    status: Literal["available", "unavailable"]
    error_code: str | None = Field(description="Model status code (ml.model.*) when unavailable, else null.")
    organization_id: str | None = Field(
        default=None,
        description="Owning organization UUID for tenant-trained models; null for platform models.",
    )


class ModelsResponse(_Strict):
    models: list[ModelEntry]


class UpliftFeatures(_Strict):
    recency_days: int = Field(ge=0)
    tenure_days: int = Field(ge=0)
    orders_90d: int = Field(ge=0)
    orders_365d: int = Field(ge=0)
    order_count: int = Field(ge=0)
    value_365d: float = Field(ge=0, allow_inf_nan=False)
    avg_order_value: float = Field(ge=0, allow_inf_nan=False)
    has_open_deal: int = Field(ge=0, le=1)


# The positional order of the booster inputs: the manifest must list exactly this order, because the boosters are
# positional and a reordered schema with the same version would score silently wrong.
UPLIFT_FEATURE_ORDER: Final[tuple[str, ...]] = tuple(UpliftFeatures.model_fields)


class UpliftItem(_Strict):
    subject_id: UUID
    features: UpliftFeatures


class UpliftScoreRequest(_Strict):
    model_version: str | None = Field(
        default=None, description="Exact version to score with. Omitted: the service default for the kind."
    )
    feature_schema_version: int = Field(ge=0)
    items: list[Any] = Field(description="Validated one by one against UpliftItem; invalid items are rejected.")


class UpliftScore(_Strict):
    subject_id: str
    uplift: float = Field(
        description="The learner's effect estimate; equals p_treated minus p_control only for the S and T learners."
    )
    p_treated: float = Field(ge=0, le=1)
    p_control: float = Field(ge=0, le=1)
    segment: Literal["persuadable", "sure_thing", "lost_cause", "do_not_disturb"]


class Rejection(_Strict):
    subject_id: str | None = Field(description="The subject id as sent, or null when it was not a string.")
    code: str
    detail: str


class UpliftScoreResponse(_Strict):
    model_name: str
    model_version: str
    feature_schema_version: int
    provenance: str
    scores: list[UpliftScore]
    rejected: list[Rejection]


class ClvFeatures(_Strict):
    frequency: int = Field(ge=0, description="Repeat purchase days: purchase_day_count - 1.")
    recency_days_since_first: int = Field(ge=0)
    tenure_days: int = Field(ge=0)
    monetary_value: float = Field(ge=0, allow_inf_nan=False)


class ClvItem(_Strict):
    subject_id: UUID
    features: ClvFeatures


class ClvScoreRequest(_Strict):
    model_version: str | None = Field(default=None)
    horizon_days: int = Field(ge=0, le=MAX_HORIZON_DAYS)
    feature_schema_version: int = Field(ge=0)
    items: list[Any] = Field(description="Validated one by one against ClvItem; invalid items are rejected.")
    organization_id: UUID | None = Field(
        default=None,
        description="Calling organization UUID; required when scoring with an organization-owned model.",
    )


class ClvScore(_Strict):
    subject_id: str
    clv: float = Field(description="Expected purchases over the horizon times expected spend, undiscounted.")
    p_alive: float = Field(ge=0, le=1)
    expected_purchases: float = Field(ge=0)
    expected_avg_value: float = Field(ge=0)
    horizon_days: int = Field(ge=0, le=MAX_HORIZON_DAYS)
    is_cold_start: bool = Field(
        description="True when spend uses the population prior: frequency is 0 or monetary_value is at most 0."
    )
    clv_low: Finite | None = Field(default=None, ge=0, description="Lower 95% parameter-uncertainty bound.")
    clv_high: Finite | None = Field(default=None, ge=0, description="Upper 95% parameter-uncertainty bound.")


class ClvScoreResponse(_Strict):
    model_name: str
    model_version: str
    feature_schema_version: int
    provenance: str
    scores: list[ClvScore]
    rejected: list[Rejection]


class ClvFitItem(_Strict):
    frequency: int = Field(ge=0, description="Repeat purchase days: purchase_day_count - 1.")
    recency_days_since_first: int = Field(ge=0)
    tenure_days: int = Field(ge=0)
    monetary_value: float = Field(ge=0, allow_inf_nan=False)


class ClvFitRequest(_Strict):
    organization_id: UUID = Field(description="Organization that owns the model trained by this request.")
    horizon_days: int = Field(ge=1, le=MAX_HORIZON_DAYS)
    bootstrap_replicates: int | None = Field(
        default=None, ge=MIN_BOOTSTRAP_REPLICATES, le=MAX_BOOTSTRAP_REPLICATES
    )
    items: list[ClvFitItem] = Field(min_length=1)


class ClvFitDiagnostics(_Strict):
    customers: int = Field(ge=0)
    repeat_customers: int = Field(ge=0)
    gg_customers: int = Field(ge=0)
    frequency_monetary_pearson: Finite | None
    frequency_monetary_spearman: Finite | None
    population_mean_spend: Finite
    purchase_rate_per_day: Finite
    population_prior_clv: Finite
    bootstrap_replicates_succeeded: int = Field(ge=0)


class ClvFitResponse(_Strict):
    model: ModelEntry
    diagnostics: ClvFitDiagnostics


# Model evaluation (``evaluation.json`` of a trained artifact) -----------------------------------------------------

EVALUATION_DECILES: Final = 10
EVALUATION_MIN_CURVE_POINTS: Final = 21
EVALUATION_MAX_CURVE_POINTS: Final = 101

EvaluationMetricKey = Literal[
    "share_of_perfect_gain",
    "spearman_true_effect",
    "pehe",
    "ate_bias",
    "policy_value_top",
    "qini_expected",
    "qini_observed",
    "auuc_observed",
    "dr_policy_value",
    "auc_persuadable",
]
EVALUATION_METRIC_KEYS: Final[tuple[str, ...]] = get_args(EvaluationMetricKey)


class EvaluationMetric(_Strict):
    key: EvaluationMetricKey = Field(description="Closed set of metric keys; the display names live in the frontend.")
    value: Finite | None = Field(description="Metric value; null when undefined.")
    ci_low: Finite | None = Field(description="Lower percentile bootstrap bound; null when not computed.")
    ci_high: Finite | None = Field(description="Upper percentile bootstrap bound; null when not computed.")


class EvaluationCurvePoint(_Strict):
    share: Finite = Field(ge=0, le=1, description="Share of contacts targeted, ranked by predicted uplift.")
    model: Finite = Field(description="Value when targeting by the model ranking.")
    random: Finite = Field(description="Expected value of random targeting.")
    perfect: Finite | None = Field(description="Value of the oracle ranking by true effect; null when unknown.")


class EvaluationCurve(_Strict):
    points: list[EvaluationCurvePoint] = Field(
        min_length=EVALUATION_MIN_CURVE_POINTS, max_length=EVALUATION_MAX_CURVE_POINTS
    )

    @field_validator("points")
    @classmethod
    def _share_ascends_from_zero_to_one(cls, points: list[EvaluationCurvePoint]) -> list[EvaluationCurvePoint]:
        shares = [point.share for point in points]
        if shares[0] != 0 or shares[-1] != 1 or any(left >= right for left, right in zip(shares, shares[1:], strict=False)):
            raise ValueError("share must ascend strictly from 0 to 1")
        return points


class EvaluationCurves(_Strict):
    qini: EvaluationCurve = Field(description="Incremental conversions per contact of the whole split.")
    uplift: EvaluationCurve = Field(description="Mean true uplift among the targeted share.")


class EvaluationDecile(_Strict):
    decile: int = Field(ge=1, le=EVALUATION_DECILES, description="1 is the highest predicted uplift.")
    rows: int = Field(ge=0)
    predicted_uplift: Finite
    true_uplift: Finite | None = Field(description="Mean true effect in the decile; null when unknown.")
    observed_uplift: Finite | None = Field(description="Treated rate minus control rate; null when a group is empty.")
    ci_low: Finite | None = Field(description="Lower bound of the 95 % interval of observed_uplift.")
    ci_high: Finite | None = Field(description="Upper bound of the 95 % interval of observed_uplift.")


class ModelEvaluation(_Strict):
    """What a trained uplift artifact knows about its own quality, measured on a held-out split of semi-synthetic data."""

    model_version: str
    learner: str = Field(description="Uplift learner of the model, one of the served learner names.")
    split: str = Field(description="Split the numbers were measured on, for example test.")
    rows: int = Field(ge=1, description="Rows of the split.")
    data_kind: Literal["semi_synthetic"]
    scenario: str = Field(description="Generator scenario the model was trained on.")
    metrics: list[EvaluationMetric] = Field(min_length=1, description="In display order; keys are unique.")
    curves: EvaluationCurves
    deciles: list[EvaluationDecile] = Field(min_length=EVALUATION_DECILES, max_length=EVALUATION_DECILES)

    @model_validator(mode="after")
    def _keys_and_deciles_are_consistent(self) -> ModelEvaluation:
        keys = [metric.key for metric in self.metrics]
        if len(set(keys)) != len(keys):
            raise ValueError("metric keys must be unique")
        if [row.decile for row in self.deciles] != list(range(1, EVALUATION_DECILES + 1)):
            raise ValueError("deciles must be numbered 1 to 10 in order")
        return self
