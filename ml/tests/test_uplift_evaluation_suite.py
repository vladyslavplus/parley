"""Known-effect and observed-outcome uplift metrics: weights act like repeated rows, an oracle score is perfect, the DR
estimate recovers the true policy value from observed outcomes, curves and deciles have the contract shape."""

from __future__ import annotations

import numpy as np
import pytest
from scipy.stats import spearmanr
from sklearn.metrics import roc_auc_score

from parley_ml.evaluation import known_effect as known
from parley_ml.evaluation.multiplicity import holm_adjust, normal_two_sided_p
from parley_ml.evaluation.uplift_suite import (
    DECILES,
    METRIC_KEYS,
    PreparedScores,
    ScoredRows,
    bootstrap_metrics,
    customer_weights,
)

TOP_SHARE = 0.2
GRID = 50


def _rcts(size: int, seed: int, propensity: float = 0.5) -> tuple[ScoredRows, np.ndarray]:
    """A randomized experiment with a known effect and a noisy but informative model."""
    rng = np.random.default_rng(seed)
    p0 = rng.uniform(0.05, 0.4, size)
    tau = np.clip(rng.normal(0.03, 0.08, size), -p0 + 0.01, 0.55)
    treatment = (rng.random(size) < propensity).astype(float)
    outcome = (rng.random(size) < p0 + treatment * tau).astype(float)
    score = tau + rng.normal(0.0, 0.05, size)
    rows = ScoredRows(
        score=score,
        treatment=treatment,
        outcome=outcome,
        tau=tau,
        p_treated=np.clip(p0 + score, 0.0, 1.0),
        p_control=p0 + rng.normal(0.0, 0.03, size),  # a deliberately imperfect outcome model
        persuadable=tau >= 0.05,
        propensity=propensity,
    )
    return rows, p0


def test_integer_weights_act_like_repeated_rows_for_the_weighted_metrics() -> None:
    rows, _ = _rcts(300, seed=1)
    weights = np.random.default_rng(2).integers(0, 4, 300).astype(float)
    repeated = np.repeat(np.arange(300), weights.astype(int))
    prepared = PreparedScores(rows, TOP_SHARE, GRID)

    first = known.spearman(prepared.ascending, prepared.tau_ascending, weights)
    expected = spearmanr(rows.score[repeated], rows.tau[repeated]).statistic
    assert first == pytest.approx(expected)

    auc = known.auc_against_label(prepared.ascending, rows.persuadable, weights)
    assert auc == pytest.approx(roc_auc_score(rows.persuadable[repeated], rows.score[repeated]))

    shares = np.linspace(0.02, 1.0, GRID)
    curve = known.expected_gain_curve(prepared.order, rows.tau, shares, weights)
    again = PreparedScores(
        ScoredRows(**{name: getattr(rows, name)[repeated] for name in ("score", "treatment", "outcome", "tau", "p_treated", "p_control", "persuadable")}, propensity=rows.propensity),
        TOP_SHARE,
        GRID,
    )
    assert curve == pytest.approx(known.expected_gain_curve(again.order, again.rows.tau, shares))
    assert known.pehe(rows.score, rows.tau, weights) == pytest.approx(known.pehe(rows.score[repeated], rows.tau[repeated]))
    assert known.ate_bias(rows.score, rows.tau, weights) == pytest.approx(
        known.ate_bias(rows.score[repeated], rows.tau[repeated])
    )


def test_an_oracle_score_is_perfect_and_a_random_score_is_not() -> None:
    rows, _ = _rcts(4000, seed=3)
    oracle = PreparedScores(
        ScoredRows(**{**rows.__dict__, "score": rows.tau, "p_treated": rows.p_control + rows.tau}), TOP_SHARE, GRID
    ).metrics()
    noise = PreparedScores(
        ScoredRows(**{**rows.__dict__, "score": np.random.default_rng(4).random(4000)}), TOP_SHARE, GRID
    ).metrics()

    assert oracle["share_of_perfect_gain"] == pytest.approx(1.0)
    assert oracle["spearman_true_effect"] == pytest.approx(1.0)
    assert oracle["pehe"] == pytest.approx(0.0)
    assert oracle["ate_bias"] == pytest.approx(0.0)
    assert oracle["auc_persuadable"] == pytest.approx(1.0)
    assert abs(noise["share_of_perfect_gain"]) < 0.15
    assert abs(noise["spearman_true_effect"]) < 0.05
    assert noise["policy_value_top"] == pytest.approx(TOP_SHARE * rows.tau.mean(), abs=0.003)
    assert oracle["policy_value_top"] > noise["policy_value_top"]
    assert set(oracle) == set(METRIC_KEYS)


def test_the_dr_and_ipw_policy_values_recover_the_true_value_from_observed_outcomes_only() -> None:
    rows, _ = _rcts(120_000, seed=5)
    prepared = PreparedScores(rows, TOP_SHARE, GRID)

    truth = prepared.metrics()["policy_value_top"]

    assert prepared.metrics()["dr_policy_value"] == pytest.approx(truth, abs=0.004)
    assert prepared.ipw_policy_value() == pytest.approx(truth, abs=0.008)
    assert prepared.metrics()["qini_observed"] > 0.0


def test_curves_and_deciles_have_the_contract_shape() -> None:
    rows, _ = _rcts(2000, seed=6)
    prepared = PreparedScores(rows, TOP_SHARE, GRID)

    curves = prepared.curves()
    for name in ("qini", "uplift"):
        shares = [point["share"] for point in curves[name]]
        assert shares[0] == 0.0 and shares[-1] == 1.0 and len(shares) == 101
        assert all(left < right for left, right in zip(shares, shares[1:], strict=False))
    last = curves["qini"][-1]
    assert last["model"] == pytest.approx(rows.tau.mean())
    assert last["random"] == pytest.approx(rows.tau.mean())
    assert last["perfect"] == pytest.approx(rows.tau.mean())
    assert curves["qini"][20]["perfect"] >= curves["qini"][20]["model"] >= curves["qini"][20]["random"]

    table = prepared.decile_table()
    assert prepared.decile_counts().sum() == 2000 and prepared.decile_counts().shape == (DECILES,)
    assert np.all(np.diff(table["predicted"]) <= 1e-12)  # decile 1 is the highest predicted uplift
    assert table["true"][0] > table["true"][-1]


def test_the_customer_bootstrap_resamples_customers_and_brackets_the_point_estimate() -> None:
    rows, _ = _rcts(3000, seed=7)
    customers = np.repeat(np.arange(1000), 3)
    _, index = np.unique(customers, return_inverse=True)
    weights = customer_weights(index, 1000, 60, seed=8)
    prepared = PreparedScores(rows, TOP_SHARE, GRID)

    assert np.all(weights[:, 0::3] == weights[:, 1::3])  # rows of one customer share one weight
    draws = bootstrap_metrics(prepared, weights)
    point = prepared.metrics()
    for key in ("policy_value_top", "pehe", "spearman_true_effect"):
        low, high = np.percentile(draws[key], [2.5, 97.5])
        assert low <= point[key] <= high


def test_holm_adjustment_is_monotone_and_the_normal_p_value_is_two_sided() -> None:
    adjusted = holm_adjust([0.01, 0.04, 0.03, 0.20])

    assert adjusted == pytest.approx([0.04, 0.09, 0.09, 0.20])
    assert normal_two_sided_p(1.96, 1.0) == pytest.approx(0.05, abs=0.001)
    assert normal_two_sided_p(-1.96, 1.0) == pytest.approx(0.05, abs=0.001)
    assert np.isnan(normal_two_sided_p(1.0, 0.0))
