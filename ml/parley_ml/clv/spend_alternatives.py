"""Gamma-Gamma spend alternatives evaluated on the CLV holdout without leakage.

Three spend estimators are paired with the same BG/NBD expected purchases:

- ``gamma_gamma``: the fitted parametric Gamma-Gamma model (population mean for cold-start customers).
- ``log_linear_spend``: Ridge regression on ``log1p(mean_repeat_value)`` over calibration repeat customers with
  features ``log1p(frequency)``, ``log1p(recency)``, ``log1p(tenure)`` and ``log1p(first_order_value)``, transformed
  back with the Duan smearing factor ``mean(exp(residuals))``.
- ``xgb_spend``: XGBoost regression on the same target and features, using a calibration-only validation split for
  early stopping and the same Duan smearing factor.

``first_order_value`` is the net amount of the customer's first calibration purchase day; no holdout information
enters any fit or feature.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Final

import numpy as np
import pandas as pd
from sklearn.linear_model import Ridge
from xgboost import XGBRegressor

from parley_ml.evaluation.intervals import interval
from parley_ml.evaluation.ranking import (
    cumulative_gains_gini,
    mean_absolute_error,
    spearman_correlation,
    top_fraction_capture,
)
from parley_ml.serving.clv import GammaGammaParameters, expected_spend

SPEND_METHODS: Final[tuple[str, ...]] = ("gamma_gamma", "log_linear_spend", "xgb_spend")
POPULATIONS: Final[tuple[str, ...]] = ("all_customers", "repeat_buyers", "single_order")
METRICS: Final[tuple[str, ...]] = (
    "clv_spearman",
    "clv_top_decile_capture",
    "clv_gini",
    "cohort_total_revenue_relative_error",
    "holdout_buyer_spend_mae",
    "holdout_buyer_spend_spearman",
)
MIN_REGRESSION_CUSTOMERS: Final = 3


@dataclass(frozen=True)
class SpendAlternativesConfig:
    ridge_alpha: float
    xgb_max_depth: int
    xgb_learning_rate: float
    xgb_n_estimators: int
    xgb_validation_fraction: float
    xgb_early_stopping_rounds: int
    random_seed: int

    def __post_init__(self) -> None:
        if self.ridge_alpha <= 0:
            raise ValueError("spend_alternatives.ridge_alpha must be positive")
        if self.xgb_max_depth < 1 or self.xgb_n_estimators < 1 or self.xgb_early_stopping_rounds < 1:
            raise ValueError("spend_alternatives XGBoost depth, estimators and early stopping must be positive")
        if self.xgb_learning_rate <= 0:
            raise ValueError("spend_alternatives.xgb_learning_rate must be positive")
        if not 0.0 < self.xgb_validation_fraction < 1.0:
            raise ValueError("spend_alternatives.xgb_validation_fraction must be between 0 and 1")
        if self.random_seed < 0:
            raise ValueError("spend_alternatives.random_seed must not be negative")


def _features(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    first_order_value: np.ndarray,
) -> np.ndarray:
    return np.column_stack(
        [
            np.log1p(np.maximum(frequency, 0.0)),
            np.log1p(np.maximum(recency, 0.0)),
            np.log1p(np.maximum(tenure, 0.0)),
            np.log1p(np.maximum(first_order_value, 0.0)),
        ]
    )


def _gg_mask(frequency: np.ndarray, monetary_value: np.ndarray) -> np.ndarray:
    return (frequency >= 1) & (monetary_value > 0) & np.isfinite(monetary_value)


def _smearing(residuals: np.ndarray) -> float:
    values = np.exp(np.clip(residuals, -50.0, 50.0))
    factor = float(np.mean(values))
    if not np.isfinite(factor) or factor <= 0:
        raise ValueError("Duan smearing factor is not finite and positive")
    return factor


def fit_predict_log_linear_spend(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    first_order_value: np.ndarray,
    mean_repeat_value: np.ndarray,
    config: SpendAlternativesConfig,
) -> np.ndarray:
    """Fit Ridge on ``log1p(mean_repeat_value)`` of calibration repeat customers and predict spend for all rows."""
    x = np.asarray(frequency, dtype=float)
    t_x = np.asarray(recency, dtype=float)
    big_t = np.asarray(tenure, dtype=float)
    first = np.asarray(first_order_value, dtype=float)
    monetary = np.asarray(mean_repeat_value, dtype=float)
    if not (x.shape == t_x.shape == big_t.shape == first.shape == monetary.shape):
        raise ValueError("spend feature arrays must have the same length")
    mask = _gg_mask(x, monetary)
    if int(mask.sum()) < MIN_REGRESSION_CUSTOMERS:
        raise ValueError("not enough repeat customers with positive monetary value for log-linear spend")
    matrix = _features(x, t_x, big_t, first)
    target = np.log1p(monetary[mask])
    model = Ridge(alpha=config.ridge_alpha)
    model.fit(matrix[mask], target)
    fitted = model.predict(matrix[mask])
    smearing = _smearing(target - fitted)
    predicted = np.expm1(model.predict(matrix)) * smearing
    return np.maximum(np.where(np.isfinite(predicted), predicted, 0.0), 0.0)


def fit_predict_xgb_spend(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    first_order_value: np.ndarray,
    mean_repeat_value: np.ndarray,
    config: SpendAlternativesConfig,
) -> np.ndarray:
    """Fit XGBoost on ``log1p(mean_repeat_value)`` with calibration-only early stopping and Duan smearing."""
    x = np.asarray(frequency, dtype=float)
    t_x = np.asarray(recency, dtype=float)
    big_t = np.asarray(tenure, dtype=float)
    first = np.asarray(first_order_value, dtype=float)
    monetary = np.asarray(mean_repeat_value, dtype=float)
    if not (x.shape == t_x.shape == big_t.shape == first.shape == monetary.shape):
        raise ValueError("spend feature arrays must have the same length")
    mask = _gg_mask(x, monetary)
    count = int(mask.sum())
    if count < MIN_REGRESSION_CUSTOMERS:
        raise ValueError("not enough repeat customers with positive monetary value for XGBoost spend")
    full_matrix = _features(x, t_x, big_t, first)
    matrix = full_matrix[mask]
    target = np.log1p(monetary[mask])
    rng = np.random.default_rng(config.random_seed)
    order = rng.permutation(count)
    validation_count = max(1, int(round(config.xgb_validation_fraction * count)))
    validation_count = min(validation_count, count - 1)
    validation = order[:validation_count]
    training = order[validation_count:]
    model = XGBRegressor(
        objective="reg:squarederror",
        eval_metric="rmse",
        tree_method="hist",
        device="cpu",
        n_jobs=1,
        max_depth=config.xgb_max_depth,
        learning_rate=config.xgb_learning_rate,
        n_estimators=config.xgb_n_estimators,
        early_stopping_rounds=config.xgb_early_stopping_rounds,
        random_state=config.random_seed,
    )
    model.fit(
        matrix[training],
        target[training],
        eval_set=[(matrix[validation], target[validation])],
        verbose=False,
    )
    fitted_training = np.asarray(model.predict(matrix[training]), dtype=float)
    smearing = _smearing(target[training] - fitted_training)
    predicted = np.expm1(np.asarray(model.predict(full_matrix), dtype=float)) * smearing
    return np.maximum(np.where(np.isfinite(predicted), predicted, 0.0), 0.0)


def first_order_values(calibration_daily: pd.DataFrame, customers: pd.Index) -> pd.Series:
    """Net amount of each customer's first calibration purchase day, reindexed to ``customers``."""
    first_rows = (
        calibration_daily.sort_values(["customer_id", "day"], kind="stable")
        .groupby("customer_id", sort=False)
        .first()["net_amount"]
        .astype(float)
    )
    return first_rows.reindex(customers).fillna(0.0).rename("first_order_value")


def _total_revenue_relative_error(predicted_value: np.ndarray, actual_revenue: np.ndarray) -> float:
    actual_total = float(np.sum(actual_revenue))
    if actual_total == 0.0:
        return float("nan")
    return float((np.sum(predicted_value) - actual_total) / actual_total)


def _spend_metrics(
    spend: np.ndarray,
    predicted_purchases: np.ndarray,
    holdout_revenue: np.ndarray,
    holdout_purchases: np.ndarray,
    decile_fraction: float,
) -> dict[str, float]:
    predicted_value = predicted_purchases * spend
    values = {
        "clv_spearman": spearman_correlation(predicted_value, holdout_revenue),
        "clv_top_decile_capture": top_fraction_capture(predicted_value, holdout_revenue, decile_fraction),
        "clv_gini": cumulative_gains_gini(predicted_value, holdout_revenue),
        "cohort_total_revenue_relative_error": _total_revenue_relative_error(predicted_value, holdout_revenue),
    }
    buyers = holdout_purchases > 0
    if int(buyers.sum()) >= 2:
        realized_spend = holdout_revenue[buyers] / holdout_purchases[buyers]
        values["holdout_buyer_spend_mae"] = mean_absolute_error(spend[buyers], realized_spend)
        values["holdout_buyer_spend_spearman"] = spearman_correlation(spend[buyers], realized_spend)
    else:
        values["holdout_buyer_spend_mae"] = float("nan")
        values["holdout_buyer_spend_spearman"] = float("nan")
    return values


def _json_number(value: float) -> float | None:
    return float(value) if np.isfinite(value) else None


def compare_spend_alternatives(
    frame: pd.DataFrame,
    gg: GammaGammaParameters,
    config: SpendAlternativesConfig,
    *,
    bootstrap_replicates: int,
    bootstrap_seed: int,
    decile_fraction: float,
) -> dict[str, Any]:
    """Paired customer-bootstrap comparison of the three spend models on the holdout."""
    required = (
        "frequency",
        "recency",
        "tenure",
        "mean_repeat_value",
        "first_order_value",
        "predicted_purchases",
        "holdout_purchases",
        "holdout_revenue",
    )
    missing = [name for name in required if name not in frame.columns]
    if missing:
        raise ValueError(f"spend comparison frame misses columns: {missing}")
    frequency = frame["frequency"].to_numpy(dtype=float)
    recency = frame["recency"].to_numpy(dtype=float)
    tenure = frame["tenure"].to_numpy(dtype=float)
    monetary = frame["mean_repeat_value"].to_numpy(dtype=float)
    first = frame["first_order_value"].to_numpy(dtype=float)
    predicted_purchases = frame["predicted_purchases"].to_numpy(dtype=float)
    holdout_purchases = frame["holdout_purchases"].to_numpy(dtype=float)
    holdout_revenue = frame["holdout_revenue"].to_numpy(dtype=float)

    spends = {
        "gamma_gamma": expected_spend(gg, frequency, monetary),
        "log_linear_spend": fit_predict_log_linear_spend(frequency, recency, tenure, first, monetary, config),
        "xgb_spend": fit_predict_xgb_spend(frequency, recency, tenure, first, monetary, config),
    }
    for method, spend in spends.items():
        if not np.all(np.isfinite(spend)):
            raise ValueError(f"{method} produced non-finite spend predictions")
        spends[method] = np.maximum(spend, 0.0)

    repeat = frequency > 0
    masks = {
        "all_customers": np.ones(len(frame), dtype=bool),
        "repeat_buyers": repeat,
        "single_order": ~repeat,
    }
    rows: list[dict[str, Any]] = []
    point: dict[str, dict[str, dict[str, float]]] = {}
    for population_index, population in enumerate(POPULATIONS):
        positions = np.flatnonzero(masks[population])
        subset_size = positions.size
        if subset_size == 0:
            raise ValueError(f"population {population} is empty")
        rng = np.random.default_rng(bootstrap_seed + population_index)
        indices = rng.integers(0, subset_size, size=(bootstrap_replicates, subset_size))
        point[population] = {}
        replicates: dict[str, dict[str, np.ndarray]] = {}
        for method in SPEND_METHODS:
            spend = spends[method][positions]
            predicted = predicted_purchases[positions]
            revenue = holdout_revenue[positions]
            purchases = holdout_purchases[positions]
            point[population][method] = _spend_metrics(
                spend, predicted, revenue, purchases, decile_fraction
            )
            replicate_values = {metric: np.empty(bootstrap_replicates, dtype=float) for metric in METRICS}
            for replicate_index, sample in enumerate(indices):
                metrics = _spend_metrics(
                    spend[sample],
                    predicted[sample],
                    revenue[sample],
                    purchases[sample],
                    decile_fraction,
                )
                for metric in METRICS:
                    replicate_values[metric][replicate_index] = metrics[metric]
            replicates[method] = replicate_values
        for method in SPEND_METHODS:
            for metric in METRICS:
                values = replicates[method][metric]
                low, high = interval(values)
                row: dict[str, Any] = {
                    "population": population,
                    "method": method,
                    "metric": metric,
                    "point": _json_number(point[population][method][metric]),
                    "ci_low": _json_number(low),
                    "ci_high": _json_number(high),
                    "delta_vs_gamma_gamma": None,
                    "delta_ci_low": None,
                    "delta_ci_high": None,
                    "share_replicates_delta_positive": None,
                    "replicates": bootstrap_replicates,
                }
                if method != "gamma_gamma":
                    delta_point = _json_number(
                        point[population][method][metric] - point[population]["gamma_gamma"][metric]
                    )
                    if delta_point is not None:
                        differences = values - replicates["gamma_gamma"][metric]
                        delta_low, delta_high = interval(differences)
                        row.update(
                            {
                                "delta_vs_gamma_gamma": delta_point,
                                "delta_ci_low": _json_number(delta_low),
                                "delta_ci_high": _json_number(delta_high),
                                "share_replicates_delta_positive": float(np.mean(differences > 0)),
                            }
                        )
                rows.append(row)
    return {
        "rows": rows,
        "point": point,
    }
