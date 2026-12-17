"""Gamma-Gamma spend alternatives: synthetic fit/predict checks, leakage guard and paired comparison."""

from __future__ import annotations

import numpy as np
import pandas as pd
import pytest

from parley_ml.clv.spend_alternatives import (
    METRICS,
    POPULATIONS,
    SPEND_METHODS,
    SpendAlternativesConfig,
    compare_spend_alternatives,
    fit_predict_log_linear_spend,
    fit_predict_xgb_spend,
)
from parley_ml.serving.clv import GammaGammaParameters

CONFIG = SpendAlternativesConfig(
    ridge_alpha=1.0,
    xgb_max_depth=2,
    xgb_learning_rate=0.1,
    xgb_n_estimators=25,
    xgb_validation_fraction=0.2,
    xgb_early_stopping_rounds=5,
    random_seed=20261216,
)


def _synthetic_population(count: int = 180, seed: int = 20261216) -> pd.DataFrame:
    rng = np.random.default_rng(seed)
    repeat = rng.random(count) < 0.65
    frequency = np.where(repeat, rng.poisson(2.5, count) + 1, 0).astype(float)
    tenure = rng.uniform(120.0, 700.0, count)
    recency = np.where(frequency > 0, rng.uniform(0.0, 1.0, count) * tenure, 0.0)
    first_order_value = rng.lognormal(mean=4.0, sigma=0.5, size=count)
    mean_repeat_value = np.where(
        frequency > 0,
        first_order_value * rng.lognormal(mean=0.0, sigma=0.3, size=count),
        0.0,
    )
    holdout_purchases = rng.poisson(np.where(frequency > 0, 1.2, 0.3), count).astype(float)
    base_spend = np.where(mean_repeat_value > 0, mean_repeat_value, first_order_value)
    realized_spend = np.where(
        holdout_purchases > 0,
        base_spend * rng.lognormal(mean=0.0, sigma=0.25, size=count),
        rng.lognormal(mean=4.2, sigma=0.3, size=count),
    )
    holdout_revenue = holdout_purchases * realized_spend
    predicted_purchases = np.maximum(
        frequency * 0.2 + 0.3 + rng.normal(0.0, 0.05, count), 0.05
    )
    return pd.DataFrame(
        {
            "frequency": frequency,
            "recency": recency,
            "tenure": tenure,
            "mean_repeat_value": mean_repeat_value,
            "first_order_value": first_order_value,
            "predicted_purchases": predicted_purchases,
            "holdout_purchases": holdout_purchases,
            "holdout_revenue": holdout_revenue,
        }
    )


def test_log_linear_and_xgb_spend_fit_finite_positive_predictions_including_cold_start() -> None:
    frame = _synthetic_population()
    frequency = frame["frequency"].to_numpy()
    recency = frame["recency"].to_numpy()
    tenure = frame["tenure"].to_numpy()
    first = frame["first_order_value"].to_numpy()
    monetary = frame["mean_repeat_value"].to_numpy()

    log_linear = fit_predict_log_linear_spend(frequency, recency, tenure, first, monetary, CONFIG)
    xgb = fit_predict_xgb_spend(frequency, recency, tenure, first, monetary, CONFIG)

    for values in (log_linear, xgb):
        assert values.shape == frequency.shape
        assert np.all(np.isfinite(values))
        assert np.all(values >= 0.0)
        assert np.all(values[frequency == 0] > 0.0)
    buyers = (frequency >= 1) & (monetary > 0)
    assert np.corrcoef(np.log1p(log_linear[buyers]), np.log1p(monetary[buyers]))[0, 1] > 0.5
    assert np.corrcoef(np.log1p(xgb[buyers]), np.log1p(monetary[buyers]))[0, 1] > 0.5

    # Predicted spend depends on first_order_value for cold-start customers (frequency=0, recency=0).
    changed_first = first.copy()
    single = frequency == 0
    changed_first[single] = changed_first[single] * 2.0
    changed_log = fit_predict_log_linear_spend(frequency, recency, tenure, changed_first, monetary, CONFIG)
    changed_xgb = fit_predict_xgb_spend(frequency, recency, tenure, changed_first, monetary, CONFIG)
    assert not np.allclose(changed_log[single], log_linear[single])
    assert not np.allclose(changed_xgb[single], xgb[single])


def test_spend_alternatives_ignore_nongg_monetary_values_and_depend_only_on_calibration_inputs() -> None:
    frame = _synthetic_population()
    frequency = frame["frequency"].to_numpy()
    recency = frame["recency"].to_numpy()
    tenure = frame["tenure"].to_numpy()
    first = frame["first_order_value"].to_numpy()
    monetary = frame["mean_repeat_value"].to_numpy()
    perturbed = monetary.copy()
    perturbed[frequency == 0] = 9999.0

    for predict in (fit_predict_log_linear_spend, fit_predict_xgb_spend):
        base = predict(frequency, recency, tenure, first, monetary, CONFIG)
        changed = predict(frequency, recency, tenure, first, perturbed, CONFIG)
        np.testing.assert_allclose(base, changed, rtol=0, atol=0)


def test_compare_spend_alternatives_returns_paired_population_metrics() -> None:
    frame = _synthetic_population()
    gg = GammaGammaParameters(p=4.0, q=2.2, v=110.0)
    result = compare_spend_alternatives(
        frame,
        gg,
        CONFIG,
        bootstrap_replicates=20,
        bootstrap_seed=20261216,
        decile_fraction=0.1,
    )
    rows = result["rows"]

    assert len(rows) == len(POPULATIONS) * len(SPEND_METHODS) * len(METRICS)
    assert {(row["population"], row["method"], row["metric"]) for row in rows} == {
        (population, method, metric)
        for population in POPULATIONS
        for method in SPEND_METHODS
        for metric in METRICS
    }
    for row in rows:
        key = (row["population"], row["method"], row["metric"])
        if key == ("single_order", "gamma_gamma", "holdout_buyer_spend_spearman"):
            # Gamma-Gamma uses one population mean for every single-order customer, so its spend ranking is tied.
            assert row["point"] is None
            assert row["ci_low"] is None and row["ci_high"] is None
        else:
            assert row["point"] is not None and np.isfinite(row["point"])
            assert row["ci_low"] is not None and row["ci_high"] is not None
            assert row["ci_low"] <= row["ci_high"]
        if row["method"] == "gamma_gamma":
            assert row["delta_vs_gamma_gamma"] is None
        elif row["delta_vs_gamma_gamma"] is not None:
            assert np.isfinite(row["delta_vs_gamma_gamma"])
            assert row["delta_ci_low"] is not None and row["delta_ci_high"] is not None
            assert row["delta_ci_low"] <= row["delta_ci_high"]
            assert 0.0 <= row["share_replicates_delta_positive"] <= 1.0


def test_spend_fitters_need_enough_repeat_customers() -> None:
    count = 3
    frequency = np.zeros(count)
    recency = np.zeros(count)
    tenure = np.full(count, 100.0)
    first = np.full(count, 20.0)
    monetary = np.zeros(count)
    with pytest.raises(ValueError, match="repeat customers"):
        fit_predict_log_linear_spend(frequency, recency, tenure, first, monetary, CONFIG)
    with pytest.raises(ValueError, match="repeat customers"):
        fit_predict_xgb_spend(frequency, recency, tenure, first, monetary, CONFIG)
    with pytest.raises(ValueError, match="ridge_alpha"):
        SpendAlternativesConfig(
            ridge_alpha=0.0,
            xgb_max_depth=2,
            xgb_learning_rate=0.1,
            xgb_n_estimators=10,
            xgb_validation_fraction=0.2,
            xgb_early_stopping_rounds=5,
            random_seed=1,
        )
