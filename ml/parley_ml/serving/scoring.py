"""Scoring math shared by the service and the stub artifact: uplift per learner, segment mapping and CLV closed forms.

The learner formulas mirror the training classes in ``parley_ml.uplift.learners``; the learner parity test keeps the two in
step. Serving imports no training code and no scikit-learn, so the serving image stays on the serve group.
"""

from __future__ import annotations

from collections.abc import Sequence
from typing import Final

import numpy as np
import xgboost as xgb

from parley_ml.serving.artifacts import (
    CALIBRATION_ARM_CONTROL,
    CALIBRATION_ARM_TREATED,
    UPLIFT_CONTROL_FILE,
    UPLIFT_DR_EFFECT_FILE,
    UPLIFT_DR_MU_CONTROL_FILE,
    UPLIFT_DR_MU_TREATED_FILE,
    UPLIFT_ENSEMBLE_MEMBERS,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_S_ISOTONIC,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_T_ISOTONIC,
    UPLIFT_LEARNER_X,
    UPLIFT_MEMBER_DR,
    UPLIFT_MEMBER_S,
    UPLIFT_MEMBER_T,
    UPLIFT_MEMBER_X,
    UPLIFT_MODEL_FILE,
    UPLIFT_TREATED_FILE,
    UPLIFT_X_MU_CONTROL_FILE,
    UPLIFT_X_MU_TREATED_FILE,
    UPLIFT_X_TAU_CONTROL_FILE,
    UPLIFT_X_TAU_TREATED_FILE,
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
# The learner family each served uplift learner scores with. A calibrated learner wraps the S or T family.
MEMBER_OF_LEARNER: Final[dict[str, str]] = {
    UPLIFT_LEARNER_S: UPLIFT_MEMBER_S,
    UPLIFT_LEARNER_S_ISOTONIC: UPLIFT_MEMBER_S,
    UPLIFT_LEARNER_T: UPLIFT_MEMBER_T,
    UPLIFT_LEARNER_T_ISOTONIC: UPLIFT_MEMBER_T,
    UPLIFT_LEARNER_X: UPLIFT_MEMBER_X,
    UPLIFT_LEARNER_DR: UPLIFT_MEMBER_DR,
}
CALIBRATED_LEARNERS: Final[tuple[str, ...]] = (UPLIFT_LEARNER_S_ISOTONIC, UPLIFT_LEARNER_T_ISOTONIC)
# Uplift, probability under treatment, probability under control: one value per scored row.
UpliftScores = tuple[np.ndarray, np.ndarray, np.ndarray]


def feature_matrix(rows: Sequence[UpliftFeatures]) -> np.ndarray:
    """Feature rows in ``UPLIFT_FEATURE_ORDER``, float32 as the boosters expect."""
    values = [[float(getattr(row, name)) for name in UPLIFT_FEATURE_ORDER] for row in rows]
    return np.asarray(values, dtype=np.float32).reshape(len(rows), len(UPLIFT_FEATURE_ORDER))


def s_layout(treatment: np.ndarray, features: np.ndarray) -> np.ndarray:
    """S-learner input: the treatment flag as feature 0, then the features in ``UPLIFT_FEATURE_ORDER``. float32."""
    return np.column_stack([treatment.astype(np.float32), features]).astype(np.float32, copy=False)


def _predict(booster: xgb.Booster, matrix: np.ndarray) -> np.ndarray:
    return np.asarray(booster.inplace_predict(matrix), dtype=np.float64)


def _s_arms(payload: UpliftPayload, matrix: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """S-learner: the one booster with the treatment flag at 1 and at 0."""
    model = payload.boosters[UPLIFT_MODEL_FILE]
    rows = matrix.shape[0]
    treated = _predict(model, s_layout(np.ones(rows, dtype=np.int8), matrix))
    control = _predict(model, s_layout(np.zeros(rows, dtype=np.int8), matrix))
    return treated, control


def _t_arms(payload: UpliftPayload, matrix: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """T-learner: the treated-arm booster and the control-arm booster score the rows."""
    return _predict(payload.boosters[UPLIFT_TREATED_FILE], matrix), _predict(payload.boosters[UPLIFT_CONTROL_FILE], matrix)


def _x_scores(payload: UpliftPayload, matrix: np.ndarray) -> UpliftScores:
    """X-learner: arms are the outcome models; uplift weights the two effect models by the treated share."""
    if payload.treated_share is None:
        raise ValueError("the X-learner needs its treated share")
    share = payload.treated_share
    boosters = payload.boosters
    treated = _predict(boosters[UPLIFT_X_MU_TREATED_FILE], matrix)
    control = _predict(boosters[UPLIFT_X_MU_CONTROL_FILE], matrix)
    tau1 = _predict(boosters[UPLIFT_X_TAU_TREATED_FILE], matrix)
    tau0 = _predict(boosters[UPLIFT_X_TAU_CONTROL_FILE], matrix)
    return share * tau0 + (1.0 - share) * tau1, treated, control


def _dr_scores(payload: UpliftPayload, matrix: np.ndarray) -> UpliftScores:
    """DR-learner: arms are the outcome models; uplift is the effect regressor on the pseudo-outcome."""
    boosters = payload.boosters
    effect = _predict(boosters[UPLIFT_DR_EFFECT_FILE], matrix)
    treated = _predict(boosters[UPLIFT_DR_MU_TREATED_FILE], matrix)
    control = _predict(boosters[UPLIFT_DR_MU_CONTROL_FILE], matrix)
    return effect, treated, control


def _member_scores(payload: UpliftPayload, matrix: np.ndarray, member: str) -> UpliftScores:
    """Uplift and arms of one learner family, uncalibrated. S and T take uplift as the arm difference."""
    if member == UPLIFT_MEMBER_X:
        return _x_scores(payload, matrix)
    if member == UPLIFT_MEMBER_DR:
        return _dr_scores(payload, matrix)
    treated, control = _s_arms(payload, matrix) if member == UPLIFT_MEMBER_S else _t_arms(payload, matrix)
    return treated - control, treated, control


def _calibrated_scores(payload: UpliftPayload, matrix: np.ndarray, member: str) -> UpliftScores:
    """An S or T learner whose two arm probabilities each pass their isotonic table (``np.interp``)."""
    if payload.calibration is None:
        raise ValueError("a calibrated learner needs its isotonic tables")
    treated, control = _s_arms(payload, matrix) if member == UPLIFT_MEMBER_S else _t_arms(payload, matrix)
    treated = _interpolate(treated, payload.calibration[CALIBRATION_ARM_TREATED])
    control = _interpolate(control, payload.calibration[CALIBRATION_ARM_CONTROL])
    return treated - control, treated, control


def _interpolate(probability: np.ndarray, table: dict[str, list[float]]) -> np.ndarray:
    return np.interp(probability, np.asarray(table["x"], dtype=np.float64), np.asarray(table["y"], dtype=np.float64))


def _ensemble_scores(payload: UpliftPayload, matrix: np.ndarray) -> UpliftScores:
    """Mean of the member uplifts; arms are the mean of the member arms (the training ensemble's definition)."""
    parts = [_member_scores(payload, matrix, member) for member in UPLIFT_ENSEMBLE_MEMBERS]
    uplift = np.mean([part[0] for part in parts], axis=0)
    treated = np.mean([part[1] for part in parts], axis=0)
    control = np.mean([part[2] for part in parts], axis=0)
    return uplift, treated, control


def predict_uplift(payload: UpliftPayload, matrix: np.ndarray) -> UpliftScores:
    """Uplift, probability under treatment and probability under control, computed as the artifact's learner computes them.

    The uplift is the learner's own score: the arm difference for S and T (calibrated or not), the effect model for DR,
    the propensity-weighted effect models for X, and the mean of the member uplifts for the ensemble.
    """
    rows = matrix.shape[0]
    if rows == 0:
        empty = np.zeros(0, dtype=np.float64)
        return empty, empty, empty
    learner = payload.learner
    if learner == UPLIFT_LEARNER_ENSEMBLE:
        return _ensemble_scores(payload, matrix)
    member = MEMBER_OF_LEARNER.get(learner)
    if member is None:
        raise ValueError(f"no uplift scoring for learner {learner!r}")
    if learner in CALIBRATED_LEARNERS:
        return _calibrated_scores(payload, matrix, member)
    return _member_scores(payload, matrix, member)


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
