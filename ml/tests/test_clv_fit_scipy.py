"""Pure NumPy/SciPy CLV fitter: PyMC-Marketing parity, deterministic bootstrap draws and guards."""

from __future__ import annotations

import warnings
from pathlib import Path
from types import SimpleNamespace
from typing import Any

import numpy as np
import pandas as pd
import pytest
from scipy.special import gammainc, gammaincinv

from parley_ml.serving import clv_fit as clv_fit_module
from parley_ml.serving.clv import (
    BetaGeoParameters,
    GammaGammaParameters,
    expected_purchases,
    expected_spend,
)
from parley_ml.serving.clv_fit import (
    FitConvergenceError,
    InsufficientDataError,
    fit_bg_nbd,
    fit_org_clv,
)
from parley_ml.serving.settings import load_serving_config

ML_ROOT = Path(__file__).resolve().parents[1]
FIT_CONFIG = load_serving_config(ML_ROOT / "configs" / "serving.yaml").clv_fit
SIMULATION_CUSTOMERS = 1_000
SIMULATION_SEED = 20261216
BG_TRUE = {"alpha": 60.0, "r": 0.8, "a": 0.2, "b": 2.5}
GG_TRUE = {"p": 4.0, "q": 2.2, "v": 110.0}


def _simulated_customers(count: int = SIMULATION_CUSTOMERS, seed: int = SIMULATION_SEED) -> pd.DataFrame:
    """Simulate BG/NBD purchase histories and Gamma-Gamma repeat spend from fixed true parameters."""
    rng = np.random.default_rng(seed)
    tenure = rng.uniform(120.0, 700.0, count)
    purchase_rate = rng.gamma(shape=BG_TRUE["r"], scale=1.0 / BG_TRUE["alpha"], size=count)
    dropout_probability = rng.beta(BG_TRUE["a"], BG_TRUE["b"], size=count)
    safe_probability = np.clip(dropout_probability, np.finfo(float).tiny, 1.0)
    churn_limit = rng.geometric(safe_probability)
    time_limit = rng.poisson(purchase_rate * tenure)
    frequency = np.minimum(churn_limit, time_limit).astype(float)
    recency = np.zeros(count)
    uniforms = rng.random(count)
    churn_limited = (churn_limit <= time_limit) & (frequency > 0)
    if np.any(churn_limited):
        shape = np.maximum(churn_limit[churn_limited], 1)
        cdf = gammainc(shape, (purchase_rate * tenure)[churn_limited])
        recency[churn_limited] = gammaincinv(shape, uniforms[churn_limited] * cdf) / purchase_rate[churn_limited]
    time_limited = (churn_limit > time_limit) & (frequency > 0)
    if np.any(time_limited):
        recency[time_limited] = tenure[time_limited] * rng.beta(
            np.maximum(time_limit[time_limited], 1), 1.0
        )
    recency = np.clip(recency, 0.0, tenure)
    value_rate = rng.gamma(shape=GG_TRUE["q"], scale=1.0 / GG_TRUE["v"], size=count)
    repeat = frequency >= 1
    monetary = np.zeros(count)
    monetary[repeat] = rng.gamma(
        shape=GG_TRUE["p"] * frequency[repeat],
        scale=1.0 / (frequency[repeat] * value_rate[repeat]),
    )
    return pd.DataFrame(
        {
            "customer_id": np.arange(count, dtype=np.int64),
            "frequency": frequency,
            "recency": recency,
            "T": tenure,
            "monetary_value": monetary,
        }
    )


def test_pure_scipy_fit_matches_pymc_marketing_map_predictions() -> None:
    import pymc_marketing.clv as clv

    data = _simulated_customers()
    x = data["frequency"].to_numpy()
    recency = data["recency"].to_numpy()
    tenure = data["T"].to_numpy()
    monetary = data["monetary_value"].to_numpy()
    gg_mask = (x >= 1) & (monetary > 0)
    bg_fit = fit_bg_nbd(
        x,
        recency,
        tenure,
        prior_sigma=FIT_CONFIG.prior_sigma,
        restart_scales=FIT_CONFIG.restart_scales,
        max_relative_gradient=FIT_CONFIG.max_relative_gradient,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
        max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
    )
    gg_fit = clv_fit_module.fit_gamma_gamma(
        x[gg_mask],
        monetary[gg_mask],
        prior_sigma=FIT_CONFIG.prior_sigma,
        restart_scales=FIT_CONFIG.restart_scales,
        max_relative_gradient=FIT_CONFIG.max_relative_gradient,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
        max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
    )
    assert bg_fit["converged"] and gg_fit["converged"]

    bg_model = clv.BetaGeoModel()
    gg_model = clv.GammaGammaModel()
    with warnings.catch_warnings():
        warnings.simplefilter("ignore")
        bg_model.fit(data=data, method="map")
        gg_model.fit(
            data=data.loc[gg_mask, ["customer_id", "frequency", "monetary_value"]].reset_index(drop=True),
            method="map",
        )
    pymc_bg = BetaGeoParameters(
        **{name: float(bg_model.fit_result[name].values.item()) for name in ("alpha", "r", "a", "b")}
    )
    pymc_gg = GammaGammaParameters(
        **{name: float(gg_model.fit_result[name].values.item()) for name in ("p", "q", "v")}
    )
    ours_bg = BetaGeoParameters(**bg_fit["parameters"])
    ours_gg = GammaGammaParameters(**gg_fit["parameters"])

    purchases_ours = expected_purchases(ours_bg, x, recency, tenure, 365.0)
    purchases_pymc = expected_purchases(pymc_bg, x, recency, tenure, 365.0)
    spend_ours = expected_spend(ours_gg, x, monetary)
    spend_pymc = expected_spend(pymc_gg, x, monetary)

    assert np.corrcoef(purchases_ours, purchases_pymc)[0, 1] > 0.99
    assert abs(np.sum(purchases_ours) - np.sum(purchases_pymc)) / np.sum(purchases_pymc) < 0.05
    assert abs(np.mean(spend_ours) - np.mean(spend_pymc)) / np.mean(spend_pymc) < 0.08
    clv_ours = np.sum(purchases_ours * spend_ours)
    clv_pymc = np.sum(purchases_pymc * spend_pymc)
    assert abs(clv_ours - clv_pymc) / clv_pymc < 0.06


def test_bootstrap_draws_are_deterministic_valid_and_order_invariant() -> None:
    data = _simulated_customers(count=500)
    x = data["frequency"].to_numpy()
    recency = data["recency"].to_numpy()
    tenure = data["T"].to_numpy()
    monetary = data["monetary_value"].to_numpy()

    first = fit_org_clv(
        x,
        recency,
        tenure,
        monetary,
        horizon_days=365,
        bootstrap_replicates=20,
        config=FIT_CONFIG,
    )
    reordered = fit_org_clv(
        x[::-1],
        recency[::-1],
        tenure[::-1],
        monetary[::-1],
        horizon_days=365,
        bootstrap_replicates=20,
        config=FIT_CONFIG,
    )

    assert first.posterior_draws.method == "bootstrap"
    assert first.posterior_draws.count == first.diagnostics["bootstrap_replicates_succeeded"]
    assert first.diagnostics["bootstrap_replicates_succeeded"] >= int(20 * FIT_CONFIG.min_bootstrap_success_ratio)
    assert first.diagnostics["customers"] == 500
    assert first.diagnostics["gg_customers"] >= FIT_CONFIG.min_repeat_customers
    assert first.diagnostics["population_mean_spend"] > 0
    assert first.diagnostics["purchase_rate_per_day"] > 0
    assert first.diagnostics["population_prior_clv"] > 0
    assert first.bg_nbd == reordered.bg_nbd
    assert first.gamma_gamma == reordered.gamma_gamma
    np.testing.assert_array_equal(first.posterior_draws.bg_a, reordered.posterior_draws.bg_a)
    np.testing.assert_array_equal(first.posterior_draws.gg_q, reordered.posterior_draws.gg_q)
    assert first.diagnostics == reordered.diagnostics


def test_fit_org_clv_rejects_insufficient_data() -> None:
    x = np.ones(10, dtype=float)
    recency = np.full(10, 5.0)
    tenure = np.full(10, 30.0)
    monetary = np.full(10, 50.0)
    with pytest.raises(InsufficientDataError):
        fit_org_clv(
            x, recency, tenure, monetary, horizon_days=365, bootstrap_replicates=10, config=FIT_CONFIG
        )


def test_fit_org_clv_raises_when_the_optimizer_fails(monkeypatch: pytest.MonkeyPatch) -> None:
    data = _simulated_customers(count=200)
    failed: dict[str, Any] = {
        "parameters": {"alpha": 1.0, "r": 1.0, "a": 0.5, "b": 1.0},
        "optimizer": {"success": False, "message": "forced failure", "iterations": 0, "gradient_norm": 1.0},
        "success": False,
        "finite": True,
        "objective": 1.0,
        "log_posterior": -1.0,
        "relative_gradient": 1.0,
        "branch": "low",
    }

    def force_failure(*_args: Any, **_kwargs: Any) -> dict[str, Any]:
        return dict(failed)

    monkeypatch.setattr(clv_fit_module, "_optimize_bg", force_failure)
    with pytest.raises(FitConvergenceError):
        fit_org_clv(
            data["frequency"].to_numpy(),
            data["recency"].to_numpy(),
            data["T"].to_numpy(),
            data["monetary_value"].to_numpy(),
            horizon_days=365,
            bootstrap_replicates=10,
            config=FIT_CONFIG,
        )


def test_line_search_stop_is_accepted_only_when_the_gradient_is_small() -> None:
    line_search_stop = SimpleNamespace(success=False, status=2)
    iteration_limit = SimpleNamespace(success=False, status=1)
    assert clv_fit_module._solver_succeeded(
        line_search_stop,
        finite=True,
        relative_gradient=5.0e-7,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
    )
    assert not clv_fit_module._solver_succeeded(
        line_search_stop,
        finite=True,
        relative_gradient=2.0e-6,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
    )
    assert not clv_fit_module._solver_succeeded(
        iteration_limit,
        finite=True,
        relative_gradient=5.0e-7,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
    )


def test_status_two_with_a_large_gradient_is_still_rejected(monkeypatch: pytest.MonkeyPatch) -> None:
    data = _simulated_customers(count=200)

    def noisy_line_search_minimize(
        _objective: Any, x0: np.ndarray, *_args: Any, **_kwargs: Any
    ) -> SimpleNamespace:
        displaced = np.asarray(x0, dtype=float).copy()
        displaced[0] += 1.0
        return SimpleNamespace(x=displaced, success=False, status=2, message="line search", nit=0)

    monkeypatch.setattr(clv_fit_module, "minimize", noisy_line_search_minimize)
    with pytest.raises(FitConvergenceError):
        fit_org_clv(
            data["frequency"].to_numpy(),
            data["recency"].to_numpy(),
            data["T"].to_numpy(),
            data["monetary_value"].to_numpy(),
            horizon_days=365,
            bootstrap_replicates=10,
            config=FIT_CONFIG,
        )


@pytest.mark.parametrize(
    ("customers", "seeds"),
    [
        (200, (15, 20261216, 20261217, 20261218)),
        (1_000, (20261216, 20261217)),
    ],
)
def test_well_specified_fits_converge_across_simulated_seeds(
    customers: int, seeds: tuple[int, ...]
) -> None:
    for seed in seeds:
        data = _simulated_customers(count=customers, seed=seed)
        x = data["frequency"].to_numpy()
        recency = data["recency"].to_numpy()
        tenure = data["T"].to_numpy()
        monetary = data["monetary_value"].to_numpy()
        gg_mask = (x >= 1) & (monetary > 0)
        bg_fit = fit_bg_nbd(
            x,
            recency,
            tenure,
            prior_sigma=FIT_CONFIG.prior_sigma,
            restart_scales=FIT_CONFIG.restart_scales,
            max_relative_gradient=FIT_CONFIG.max_relative_gradient,
            line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
            max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
        )
        gg_fit = clv_fit_module.fit_gamma_gamma(
            x[gg_mask],
            monetary[gg_mask],
            prior_sigma=FIT_CONFIG.prior_sigma,
            restart_scales=FIT_CONFIG.restart_scales,
            max_relative_gradient=FIT_CONFIG.max_relative_gradient,
            line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
            max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
        )
        assert bg_fit["converged"], f"BG/NBD did not converge for {customers} customers, seed {seed}"
        assert gg_fit["converged"], f"Gamma-Gamma did not converge for {customers} customers, seed {seed}"
        organization_fit = fit_org_clv(
            x,
            recency,
            tenure,
            monetary,
            horizon_days=365,
            bootstrap_replicates=10,
            config=FIT_CONFIG,
        )
        assert organization_fit.diagnostics["bootstrap_replicates_succeeded"] >= int(
            10 * FIT_CONFIG.min_bootstrap_success_ratio
        ), f"bootstrap did not converge for {customers} customers, seed {seed}"


def test_gamma_gamma_fit_is_scale_invariant() -> None:
    data = _simulated_customers()
    x = data["frequency"].to_numpy()
    monetary = data["monetary_value"].to_numpy()
    gg_mask = (x >= 1) & (monetary > 0)
    gg_x = x[gg_mask]
    gg_m = monetary[gg_mask]

    def fit(values: np.ndarray) -> dict[str, Any]:
        return clv_fit_module.fit_gamma_gamma(
            gg_x,
            values,
            prior_sigma=FIT_CONFIG.prior_sigma,
            restart_scales=FIT_CONFIG.restart_scales,
            max_relative_gradient=FIT_CONFIG.max_relative_gradient,
            line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
            max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
        )

    base = fit(gg_m)
    factor = 1.0e4
    scaled = fit(gg_m * factor)
    assert base["converged"] and scaled["converged"]

    base_parameters = GammaGammaParameters(**base["parameters"])
    scaled_parameters = GammaGammaParameters(**scaled["parameters"])
    assert scaled_parameters.p == pytest.approx(base_parameters.p, rel=1.0e-5)
    assert scaled_parameters.q == pytest.approx(base_parameters.q, rel=1.0e-5)
    assert scaled_parameters.v / factor == pytest.approx(base_parameters.v, rel=1.0e-5)
    base_spend = expected_spend(base_parameters, gg_x, gg_m)
    scaled_spend = expected_spend(scaled_parameters, gg_x, gg_m * factor) / factor
    np.testing.assert_allclose(scaled_spend, base_spend, rtol=1.0e-5, atol=1.0e-8)


def test_optimize_gg_uses_the_projected_gradient_at_the_upper_p_bound() -> None:
    data = _simulated_customers(count=200)
    x = data["frequency"].to_numpy()
    gg_mask = x >= 1
    gg_x = x[gg_mask]
    m = np.full(gg_x.size, 29.0)
    monetary_scale = float(np.mean(m))
    start = clv_fit_module._gg_start(gg_x, m, monetary_scale)
    entry = clv_fit_module._optimize_gg(
        gg_x,
        m,
        start,
        prior_sigma=FIT_CONFIG.prior_sigma,
        monetary_scale=monetary_scale,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
    )
    assert entry["success"] and entry["finite"]
    assert entry["parameters"]["p"] == pytest.approx(clv_fit_module.MAX_SHAPE_PARAMETER, rel=1.0e-9)
    assert entry["relative_gradient"] <= FIT_CONFIG.max_relative_gradient


@pytest.mark.parametrize("factor", [1.0, 1.0e7])
def test_gg_vector_from_parameters_starts_in_normalized_units(factor: float) -> None:
    monetary_scale = 100.0 * factor
    parameters = {"p": 4.0, "q": 2.2, "v": 110.0 * factor}
    vector = clv_fit_module._gg_vector_from_parameters(parameters, monetary_scale)
    assert np.exp(vector[0]) == pytest.approx(4.0, rel=1.0e-12)
    assert np.exp(vector[1]) == pytest.approx(1.2, rel=1.0e-12)
    assert np.exp(vector[2]) == pytest.approx(1.1, rel=1.0e-12)


@pytest.mark.parametrize("factor", [1.0, 1.0e7])
def test_gamma_gamma_starts_and_restarts_are_in_normalized_units(
    monkeypatch: pytest.MonkeyPatch, factor: float
) -> None:
    data = _simulated_customers(count=400)
    x = data["frequency"].to_numpy()
    monetary = data["monetary_value"].to_numpy()
    gg_mask = (x >= 1) & (monetary > 0)
    gg_x = x[gg_mask]
    gg_m = monetary[gg_mask] * factor
    original_minimize = clv_fit_module.minimize
    starts: list[np.ndarray] = []
    results: list[np.ndarray] = []

    def recording_minimize(objective: Any, x0: np.ndarray, *args: Any, **kwargs: Any) -> Any:
        starts.append(np.asarray(x0, dtype=float).copy())
        result = original_minimize(objective, x0, *args, **kwargs)
        results.append(np.asarray(result.x, dtype=float).copy())
        return result

    monkeypatch.setattr(clv_fit_module, "minimize", recording_minimize)
    fit = clv_fit_module.fit_gamma_gamma(
        gg_x,
        gg_m,
        prior_sigma=FIT_CONFIG.prior_sigma,
        restart_scales=FIT_CONFIG.restart_scales,
        max_relative_gradient=FIT_CONFIG.max_relative_gradient,
        line_search_max_relative_gradient=FIT_CONFIG.line_search_max_relative_gradient,
        max_relative_objective_gap=FIT_CONFIG.max_relative_objective_gap,
    )

    assert fit["converged"]
    assert len(starts) == 3
    assert np.exp(starts[0][0]) == pytest.approx(1.0, rel=1.0e-12)
    assert np.exp(starts[0][1]) == pytest.approx(1.0, rel=1.0e-12)
    assert np.exp(starts[0][2]) == pytest.approx(1.0, rel=1.0e-12)
    for index, restart_scale in enumerate(FIT_CONFIG.restart_scales, start=1):
        expected = [
            min(
                max(np.exp(results[0][0]) * restart_scale, clv_fit_module.MIN_PARAMETER),
                clv_fit_module.MAX_SHAPE_PARAMETER - 1e-6,
            ),
            min(
                max(np.exp(results[0][1]) * restart_scale, clv_fit_module.MIN_PARAMETER),
                clv_fit_module.MAX_SHAPE_PARAMETER - 1e-6,
            ),
            min(
                max(np.exp(results[0][2]) * restart_scale, clv_fit_module.MIN_PARAMETER),
                clv_fit_module.MAX_RATE_PARAMETER - 1e-6,
            ),
        ]
        for component, expected_value in enumerate(expected):
            assert np.exp(starts[index][component]) == pytest.approx(expected_value, rel=1.0e-6)
        assert np.exp(starts[index][2]) == pytest.approx(
            restart_scale * np.exp(results[0][2]), rel=1.0e-6
        )
