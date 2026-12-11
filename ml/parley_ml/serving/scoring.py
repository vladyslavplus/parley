"""Scoring math shared by the service and the stub artifact: uplift per learner, segment mapping and CLV closed forms."""

from __future__ import annotations

from collections.abc import Sequence
from typing import Final

import numpy as np

from parley_ml.serving.artifacts import (
    UPLIFT_CONTROL_FILE,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_T,
    UPLIFT_MODEL_FILE,
    UPLIFT_TREATED_FILE,
    UpliftPayload,
)
from parley_ml.serving.clv import (
    BetaGeoParameters,
    GammaGammaParameters,
    expected_purchases,
    expected_spend,
    probability_alive,
)
from parley_ml.serving.schemas import UPLIFT_FEATURE_ORDER as SCHEMA_FEATURE_ORDER
from parley_ml.serving.schemas import UpliftFeatures

UPLIFT_FEATURE_ORDER: Final[tuple[str, ...]] = SCHEMA_FEATURE_ORDER
SEGMENT_DO_NOT_DISTURB: Final = "do_not_disturb"
SEGMENT_PERSUADABLE: Final = "persuadable"
SEGMENT_SURE_THING: Final = "sure_thing"
SEGMENT_LOST_CAUSE: Final = "lost_cause"


def feature_matrix(rows: Sequence[UpliftFeatures]) -> np.ndarray:
    """Feature rows in ``UPLIFT_FEATURE_ORDER``, float32 as the boosters expect."""
    values = [[float(getattr(row, name)) for name in UPLIFT_FEATURE_ORDER] for row in rows]
    return np.asarray(values, dtype=np.float32).reshape(len(rows), len(UPLIFT_FEATURE_ORDER))


def s_layout(treatment: np.ndarray, features: np.ndarray) -> np.ndarray:
    """S-learner input: the treatment flag as feature 0, then the features in ``UPLIFT_FEATURE_ORDER``. float32."""
    return np.column_stack([treatment.astype(np.float32), features]).astype(np.float32, copy=False)


def predict_uplift(payload: UpliftPayload, matrix: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Response probabilities under treatment and under control, from the learner the artifact names.

    S-learner: the one booster gets the treatment flag set to 1 and to 0. T-learner: each arm's booster scores the rows.
    """
    rows = matrix.shape[0]
    if rows == 0:
        empty = np.zeros(0, dtype=np.float64)
        return empty, empty
    if payload.learner == UPLIFT_LEARNER_S:
        model = payload.boosters[UPLIFT_MODEL_FILE]
        p_treated = model.inplace_predict(s_layout(np.ones(rows, dtype=np.int8), matrix))
        p_control = model.inplace_predict(s_layout(np.zeros(rows, dtype=np.int8), matrix))
    elif payload.learner == UPLIFT_LEARNER_T:
        p_treated = payload.boosters[UPLIFT_TREATED_FILE].inplace_predict(matrix)
        p_control = payload.boosters[UPLIFT_CONTROL_FILE].inplace_predict(matrix)
    else:
        raise ValueError(f"no uplift scoring for learner {payload.learner!r}")
    return np.asarray(p_treated, dtype=np.float64), np.asarray(p_control, dtype=np.float64)


def segment_of(uplift: float, p_control: float, rules: dict[str, float]) -> str:
    """First matching rule wins: do not disturb, then persuadable, then sure thing, else lost cause."""
    if uplift < rules["do_not_disturb_uplift_below"]:
        return SEGMENT_DO_NOT_DISTURB
    if uplift >= rules["persuadable_uplift_at_least"]:
        return SEGMENT_PERSUADABLE
    if p_control >= rules["sure_thing_control_rate_at_least"]:
        return SEGMENT_SURE_THING
    return SEGMENT_LOST_CAUSE


def clv_values(
    transactions: BetaGeoParameters,
    spend: GammaGammaParameters,
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    monetary_value: np.ndarray,
    horizon: float,
) -> dict[str, np.ndarray]:
    """Closed-form CLV outputs for items that already passed domain validation."""
    purchases = expected_purchases(transactions, frequency, recency, tenure, horizon)
    average = expected_spend(spend, frequency, monetary_value)
    return {
        "clv": purchases * average,
        "p_alive": probability_alive(transactions, frequency, recency, tenure),
        "expected_purchases": purchases,
        "expected_avg_value": average,
    }
