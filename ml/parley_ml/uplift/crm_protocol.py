"""Shared fitting protocol of the ``crm_uplift`` benchmark and the product model: customer-level splits and learner fits.

A learner is a name in config resolved through ``make_uplift_learner``. Every split is by customer, so the rows of one
customer (one per snapshot) are never on two sides of a split.
"""

from __future__ import annotations

from typing import Any

import numpy as np
import pandas as pd

from parley_ml.evaluation.uplift_suite import ScoredRows
from parley_ml.features.crm import FEATURE_FIELDS
from parley_ml.uplift.crm_generator import ARM_COLUMN, OUTCOME_COLUMN, TAU_COLUMN, customer_folds
from parley_ml.uplift.crm_panel import CUSTOMER_COLUMN
from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import BoosterSettings, SLearner, TLearner, make_uplift_learner

OUTCOME_NAME = "conversion"


def feature_matrix(frame: pd.DataFrame) -> np.ndarray:
    return frame[list(FEATURE_FIELDS)].to_numpy(dtype=np.float32)


def split_arrays(frame: pd.DataFrame, name: str) -> SplitArrays:
    return SplitArrays(
        name=name,
        features=feature_matrix(frame),
        treatment=frame[ARM_COLUMN].to_numpy(dtype=np.int8),
        labels={OUTCOME_NAME: frame[OUTCOME_COLUMN].to_numpy(dtype=np.int8)},
    )


def booster_settings(
    params: dict[str, Any], seed: int, nthread: int, early_stopping_rounds: int, max_rounds: int
) -> BoosterSettings:
    return BoosterSettings(
        params={**params, "seed": seed, "nthread": nthread},
        early_stopping_rounds=early_stopping_rounds,
        max_rounds=max_rounds,
    )


def split_validation(customers: np.ndarray, share: float, seed: int) -> tuple[np.ndarray, np.ndarray]:
    """Unique customers split into (fit, validation) parts by a seeded permutation; ``share`` goes to validation."""
    unique = np.unique(customers)
    order = np.random.default_rng(seed).permutation(unique.shape[0])
    count = round(share * unique.shape[0])
    return unique[order[count:]], unique[order[:count]]


def fit_learner(
    name: str, fit_rows: pd.DataFrame, stop_rows: pd.DataFrame, settings: BoosterSettings
) -> tuple[SLearner | TLearner, dict[str, int]]:
    """Fit a learner on ``fit_rows``, early-stopped on ``stop_rows``. Returns it with the boosting rounds kept."""
    learner = make_uplift_learner(name)
    rounds = learner.fit(split_arrays(fit_rows, "fit"), split_arrays(stop_rows, "stop"), OUTCOME_NAME, settings)
    return learner, rounds


def predict_arms(learner: SLearner | TLearner, frame: pd.DataFrame) -> tuple[np.ndarray, np.ndarray]:
    """Predicted outcome probability under treatment and under control, as float64."""
    treated, control = learner.predict_arms(feature_matrix(frame))
    return np.asarray(treated, dtype=np.float64), np.asarray(control, dtype=np.float64)


def cross_fit(
    frame: pd.DataFrame,
    names: tuple[str, ...],
    settings: BoosterSettings,
    folds: int,
    validation_share: float,
    split_seed: int,
) -> dict[str, tuple[np.ndarray, np.ndarray]]:
    """Out-of-fold ``(p_treated, p_control)`` of every learner for every row of ``frame``.

    Customers are dealt into ``folds`` folds. For each fold the other customers are split again into a fitting part and a
    validation part that early-stops the boosters; the held-out fold is predicted by that fit and never used before.
    """
    customers = frame[CUSTOMER_COLUMN].to_numpy()
    fold_of = customer_folds(customers, folds, split_seed)
    row_fold = np.array([fold_of[str(customer)] for customer in customers])
    predictions = {name: (np.zeros(len(frame)), np.zeros(len(frame))) for name in names}
    for fold in range(folds):
        held = row_fold == fold
        fit_customers, stop_customers = split_validation(customers[~held], validation_share, split_seed + 1 + fold)
        in_fit = pd.Series(customers).isin(set(fit_customers.tolist())).to_numpy()
        in_stop = pd.Series(customers).isin(set(stop_customers.tolist())).to_numpy()
        fit_rows, stop_rows, held_rows = frame.loc[in_fit], frame.loc[in_stop], frame.loc[held]
        for name in names:
            learner, _ = fit_learner(name, fit_rows, stop_rows, settings)
            treated, control = predict_arms(learner, held_rows)
            predictions[name][0][held] = treated
            predictions[name][1][held] = control
    return predictions


def scored_rows(
    frame: pd.DataFrame,
    p_treated: np.ndarray,
    p_control: np.ndarray,
    propensity: float,
    persuadable_tau_at_least: float,
) -> ScoredRows:
    """Out-of-sample predictions of ``frame`` rows with the data to judge them (true effect from the generator)."""
    tau = frame[TAU_COLUMN].to_numpy(dtype=float)
    return ScoredRows(
        score=p_treated - p_control,
        treatment=frame[ARM_COLUMN].to_numpy(dtype=float),
        outcome=frame[OUTCOME_COLUMN].to_numpy(dtype=float),
        tau=tau,
        p_treated=p_treated,
        p_control=p_control,
        persuadable=tau >= persuadable_tau_at_least,
        propensity=propensity,
    )
