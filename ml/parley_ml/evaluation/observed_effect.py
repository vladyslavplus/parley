"""Uplift metrics from observed outcomes only: valid on any randomized experiment, with or without a known true effect.

All functions take row weights (customer-bootstrap draws) and the known treatment propensity ``e`` (share of treated
rows by design; the weighted treated share when not given).

- Gain curve ``g(k) = Y_T(k) / N_T - Y_C(k) / N_C``: responders among the top ``k`` of the ranking, each arm over its whole
  size. ``g(1)`` is the observed average treatment effect. ``qini_observed`` is the mean gap between ``g`` and the random
  line ``k * g(1)``, ``auuc_observed`` the area under the cumulative uplift curve per contact.
- IPW and DR policy value: incremental conversions per contact of treating the top share, estimated without the true
  effect. DR adds the model's outcome predictions ``m1``, ``m0`` (out-of-fold) as a control variate:
  ``mean(pi * ((m1 - m0) + T (Y - m1) / e - (1 - T) (Y - m0) / (1 - e)))``.
- Decile table: predicted uplift and observed uplift (treated rate minus control rate) per decile of the ranking.
"""

from __future__ import annotations

import numpy as np

from parley_ml.evaluation.uplift import RankedSample, joint_counts


def propensity_of(treatment: np.ndarray, weights: np.ndarray | None, given: float | None) -> float:
    if given is not None:
        return given
    w = np.ones(treatment.shape[0]) if weights is None else weights
    return float(np.sum(w * treatment) / np.sum(w))


def gain_curve_metrics(sample: RankedSample, shares: np.ndarray, weights: np.ndarray | None) -> dict[str, float]:
    """``qini_observed`` and ``auuc_observed`` per contact, on the grid ``shares`` (right endpoints, last one is 1)."""
    counts = joint_counts(sample, weights, shares)
    total_treated, total_control = float(counts["nt"][-1]), float(counts["nc"][-1])
    total_rows = total_treated + total_control
    if total_treated <= 0.0 or total_control <= 0.0:
        return {"qini_observed": float("nan"), "auuc_observed": float("nan")}
    gain = counts["yt"] / total_treated - counts["yc"] / total_control
    qini = float(np.sum(gain - shares * gain[-1]) / (shares.shape[0] + 1))
    with np.errstate(divide="ignore", invalid="ignore"):
        uplift = counts["yt"] / counts["nt"] - counts["yc"] / counts["nc"]
    cumulative = np.nan_to_num(uplift) * (counts["nt"] + counts["nc"])
    auuc = float(np.sum(cumulative) / (shares.shape[0] + 1) / total_rows)
    return {"qini_observed": qini, "auuc_observed": auuc}


def ipw_policy_value(
    mask: np.ndarray,
    treatment: np.ndarray,
    outcome: np.ndarray,
    weights: np.ndarray | None,
    propensity: float | None,
) -> float:
    e = propensity_of(treatment, weights, propensity)
    pseudo = treatment * outcome / e - (1.0 - treatment) * outcome / (1.0 - e)
    return _mean_over_all(pseudo * mask, weights)


def dr_policy_value(
    mask: np.ndarray,
    treatment: np.ndarray,
    outcome: np.ndarray,
    p_treated: np.ndarray,
    p_control: np.ndarray,
    weights: np.ndarray | None,
    propensity: float | None,
) -> float:
    e = propensity_of(treatment, weights, propensity)
    pseudo = (
        (p_treated - p_control)
        + treatment * (outcome - p_treated) / e
        - (1.0 - treatment) * (outcome - p_control) / (1.0 - e)
    )
    return _mean_over_all(pseudo * mask, weights)


def _mean_over_all(values: np.ndarray, weights: np.ndarray | None) -> float:
    if weights is None:
        return float(np.mean(values))
    total = float(np.sum(weights))
    return float(np.sum(weights * values) / total) if total > 0.0 else float("nan")


def decile_ids(order: np.ndarray, bins: int) -> np.ndarray:
    """Decile of every row (0 = highest score) for a descending ``order``; equal row counts by position."""
    size = order.shape[0]
    ids = np.empty(size, dtype=np.int64)
    ids[order] = np.minimum(np.arange(size) * bins // size, bins - 1)
    return ids


def decile_table(
    ids: np.ndarray,
    bins: int,
    score: np.ndarray,
    treatment: np.ndarray,
    outcome: np.ndarray,
    tau: np.ndarray | None,
    weights: np.ndarray | None,
) -> dict[str, np.ndarray]:
    """Per-decile weighted means: predicted uplift, observed uplift (NaN when an arm is empty) and true uplift."""
    w = np.ones(ids.shape[0]) if weights is None else weights

    def per_bin(values: np.ndarray) -> np.ndarray:
        return np.bincount(ids, weights=w * values, minlength=bins)

    total = per_bin(np.ones(ids.shape[0]))
    treated, control = per_bin(treatment), per_bin(1.0 - treatment)
    with np.errstate(divide="ignore", invalid="ignore"):
        observed = per_bin(treatment * outcome) / treated - per_bin((1.0 - treatment) * outcome) / control
        table = {
            "predicted": per_bin(score) / total,
            "observed": np.where((treated > 0.0) & (control > 0.0), observed, np.nan),
        }
        if tau is not None:
            table["true"] = per_bin(tau) / total
    return table
