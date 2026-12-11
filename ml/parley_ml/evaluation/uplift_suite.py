"""One evaluation of scored rows: the metric set of the evaluation contract, curves, deciles and customer bootstrap.

``PreparedScores`` sorts the rows once; the metrics are then cheap to evaluate under row weights, which is how the customer
bootstrap runs (all rows of a customer share one Poisson weight, so customers are resampled, not rows).

Metric keys are the closed set of ``docs/ignored/plans/model-evaluation-contract.md``. Truth-based keys need the true effect
``tau``; the observed keys (``qini_observed``, ``auuc_observed``, ``dr_policy_value``) never use it.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Final

import numpy as np

from parley_ml.evaluation import known_effect as known
from parley_ml.evaluation import observed_effect as observed
from parley_ml.evaluation.intervals import interval
from parley_ml.evaluation.uplift import RankedSample, rank_sample, uniform_grid

METRIC_KEYS: Final[tuple[str, ...]] = (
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
)
# Better direction per metric: +1 higher is better, -1 lower is better, 0 closer to zero is better.
METRIC_DIRECTION: Final[dict[str, int]] = {
    "share_of_perfect_gain": 1,
    "spearman_true_effect": 1,
    "pehe": -1,
    "ate_bias": 0,
    "policy_value_top": 1,
    "qini_expected": 1,
    "qini_observed": 1,
    "auuc_observed": 1,
    "dr_policy_value": 1,
    "auc_persuadable": 1,
}
DECILES: Final = 10
CURVE_POINTS: Final = 101


@dataclass(frozen=True)
class ScoredRows:
    """Out-of-sample predictions with the data to judge them. ``tau`` and ``persuadable`` need a known effect."""

    score: np.ndarray  # predicted uplift
    treatment: np.ndarray  # 1 treated, 0 control
    outcome: np.ndarray  # observed 0/1
    tau: np.ndarray  # true effect
    p_treated: np.ndarray  # predicted outcome probability under treatment (for the DR estimate)
    p_control: np.ndarray
    persuadable: np.ndarray  # boolean label of the true effect
    propensity: float  # treated share by design


class PreparedScores:
    def __init__(self, rows: ScoredRows, top_share: float, grid_points: int) -> None:
        self.rows = rows
        size = rows.score.shape[0]
        self.size = size
        self.order = np.argsort(-rows.score, kind="stable")
        self.ascending = self.order[::-1]
        self.tau_ascending = np.argsort(rows.tau, kind="stable")
        self.perfect_order = np.argsort(-rows.tau, kind="stable")
        count = max(1, round(top_share * size))
        self.top = known.top_mask(self.order, count)
        self.perfect_top = known.top_mask(self.perfect_order, count)
        self.sample: RankedSample = rank_sample(rows.score, rows.treatment, rows.outcome)
        self.grid = uniform_grid(grid_points)
        self.deciles = observed.decile_ids(self.order, DECILES)

    def metrics(self, weights: np.ndarray | None = None) -> dict[str, float]:
        rows = self.rows
        values = {
            "share_of_perfect_gain": known.share_of_perfect_gain(rows.tau, self.top, self.perfect_top, weights),
            "spearman_true_effect": known.spearman(self.ascending, self.tau_ascending, weights),
            "pehe": known.pehe(rows.score, rows.tau, weights),
            "ate_bias": known.ate_bias(rows.score, rows.tau, weights),
            "policy_value_top": known.policy_value(rows.tau, self.top, weights),
            "qini_expected": known.qini_expected(self.order, rows.tau, self.grid, weights),
            "dr_policy_value": observed.dr_policy_value(
                self.top, rows.treatment, rows.outcome, rows.p_treated, rows.p_control, weights, rows.propensity
            ),
            "auc_persuadable": known.auc_against_label(self.ascending, rows.persuadable, weights),
        }
        values.update(observed.gain_curve_metrics(self.sample, self.grid, weights))
        return {key: float(values[key]) for key in METRIC_KEYS}

    def ipw_policy_value(self, weights: np.ndarray | None = None) -> float:
        rows = self.rows
        return observed.ipw_policy_value(self.top, rows.treatment, rows.outcome, weights, rows.propensity)

    def decile_table(self, weights: np.ndarray | None = None) -> dict[str, np.ndarray]:
        rows = self.rows
        return observed.decile_table(self.deciles, DECILES, rows.score, rows.treatment, rows.outcome, rows.tau, weights)

    def decile_counts(self) -> np.ndarray:
        return np.bincount(self.deciles, minlength=DECILES)

    def curves(self) -> dict[str, list[dict[str, float | None]]]:
        """Qini (expected gain per contact) and uplift (mean true effect among the targeted share) curves, 0..1."""
        shares = np.linspace(0.0, 1.0, CURVE_POINTS)
        tau = self.rows.tau
        model = known.expected_gain_curve(self.order, tau, shares)
        perfect = known.expected_gain_curve(self.perfect_order, tau, shares)
        ate = float(np.mean(tau))
        qini = [
            {"share": float(s), "model": float(m), "random": float(s * ate), "perfect": float(p)}
            for s, m, p in zip(shares, model, perfect, strict=True)
        ]
        first_model, first_perfect = float(tau[self.order[0]]), float(tau[self.perfect_order[0]])
        uplift = []
        for share, m, p in zip(shares, model, perfect, strict=True):
            if share == 0.0:
                uplift.append({"share": 0.0, "model": first_model, "random": ate, "perfect": first_perfect})
            else:
                uplift.append({"share": float(share), "model": float(m / share), "random": ate, "perfect": float(p / share)})
        return {"qini": qini, "uplift": uplift}


def customer_weights(customer_index: np.ndarray, customers: int, replicates: int, seed: int) -> np.ndarray:
    """Poisson(1) weights per customer expanded to rows, shape (replicates, rows), float32 to save memory."""
    rng = np.random.default_rng(seed)
    per_customer = rng.poisson(1.0, size=(replicates, customers)).astype(np.float32)
    return per_customer[:, customer_index]


def bootstrap_metrics(prepared: PreparedScores, weight_matrix: np.ndarray) -> dict[str, np.ndarray]:
    """Metric draws, one per weight row: ``{key: array(replicates)}``."""
    draws: dict[str, list[float]] = {key: [] for key in METRIC_KEYS}
    for weights in weight_matrix:
        values = prepared.metrics(weights.astype(np.float64))
        for key in METRIC_KEYS:
            draws[key].append(values[key])
    return {key: np.asarray(values) for key, values in draws.items()}


def bootstrap_deciles(prepared: PreparedScores, weight_matrix: np.ndarray) -> dict[str, np.ndarray]:
    """Decile table draws: ``{name: array(replicates, DECILES)}``."""
    collected: dict[str, list[np.ndarray]] = {}
    for weights in weight_matrix:
        for name, values in prepared.decile_table(weights.astype(np.float64)).items():
            collected.setdefault(name, []).append(values)
    return {name: np.vstack(values) for name, values in collected.items()}


def percentile_interval(draws: np.ndarray) -> tuple[float | None, float | None]:
    low, high = interval(draws)
    return (None if not np.isfinite(low) else low, None if not np.isfinite(high) else high)
