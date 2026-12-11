"""Uplift metrics when the true individual effect is known (semi-synthetic data). Every function takes optional row weights.

Weights make the same code serve point estimates (no weights) and customer-level bootstrap draws (Poisson weights).
``score`` is the predicted uplift; ``tau`` the true effect. Units are probability points per contact of the evaluated
rows, so values are comparable across sample sizes.

- ``pehe``: root of the mean squared error of the predicted effect (root PEHE).
- ``ate_bias``: mean predicted effect minus mean true effect.
- ``policy_value_top``: incremental conversions per contact of treating the top ``k`` rows by score, with the true
  effect: ``sum over the top rows of tau / n``.
- ``share_of_perfect_gain``: gain of the top rows over the population mean effect, divided by the same gain of the top
  rows chosen by the true effect (the oracle).
- ``spearman_true_effect``: rank correlation of the score with the true effect.
- ``qini_expected``: area between the cumulative true-gain curve of the score ranking and the random line, on a grid.
- ``auc_persuadable``: AUC of the score against a boolean "persuadable" label of the true effect.

Ranks of the weighted rank correlation and of the AUC use the order of the rows; equal scores are ordered by position,
which is exact for continuous scores.
"""

from __future__ import annotations

import numpy as np


def weighted_mean(values: np.ndarray, weights: np.ndarray | None) -> float:
    if weights is None:
        return float(np.mean(values))
    total = float(np.sum(weights))
    return float(np.sum(weights * values) / total) if total > 0.0 else float("nan")


def pehe(score: np.ndarray, tau: np.ndarray, weights: np.ndarray | None = None) -> float:
    return float(np.sqrt(weighted_mean((score - tau) ** 2, weights)))


def ate_bias(score: np.ndarray, tau: np.ndarray, weights: np.ndarray | None = None) -> float:
    return weighted_mean(score - tau, weights)


def top_mask(order: np.ndarray, count: int) -> np.ndarray:
    """Boolean mask of the first ``count`` rows of a descending ``order`` (indices into the rows)."""
    mask = np.zeros(order.shape[0], dtype=bool)
    mask[order[:count]] = True
    return mask


def policy_value(tau: np.ndarray, mask: np.ndarray, weights: np.ndarray | None = None) -> float:
    """Incremental conversions per contact of treating the masked rows: ``sum(w * tau * mask) / sum(w)``."""
    values = tau * mask
    return weighted_mean(values, weights)


def gain_over_mean(tau: np.ndarray, mask: np.ndarray, weights: np.ndarray | None = None) -> float:
    """Mean true effect in the masked rows minus the mean over all rows."""
    w = np.ones(tau.shape[0]) if weights is None else weights
    selected = float(np.sum(w * mask))
    if selected <= 0.0:
        return float("nan")
    return float(np.sum(w * tau * mask) / selected) - weighted_mean(tau, weights)


def share_of_perfect_gain(
    tau: np.ndarray, model_mask: np.ndarray, perfect_mask: np.ndarray, weights: np.ndarray | None = None
) -> float:
    perfect = gain_over_mean(tau, perfect_mask, weights)
    if not perfect > 0.0:
        return float("nan")
    return gain_over_mean(tau, model_mask, weights) / perfect


def weighted_midranks(order: np.ndarray, weights: np.ndarray | None) -> np.ndarray:
    """Weighted midrank of every row for an ascending ``order``: cumulative weight before the row plus half its own."""
    size = order.shape[0]
    ordered = np.ones(size) if weights is None else weights[order]
    ranks = np.empty(size)
    ranks[order] = np.cumsum(ordered) - ordered / 2.0
    return ranks


def weighted_correlation(first: np.ndarray, second: np.ndarray, weights: np.ndarray | None) -> float:
    w = np.ones(first.shape[0]) if weights is None else weights
    total = float(np.sum(w))
    if total <= 0.0:
        return float("nan")
    mean_first = float(np.sum(w * first) / total)
    mean_second = float(np.sum(w * second) / total)
    cov = float(np.sum(w * (first - mean_first) * (second - mean_second)) / total)
    var_first = float(np.sum(w * (first - mean_first) ** 2) / total)
    var_second = float(np.sum(w * (second - mean_second) ** 2) / total)
    if var_first <= 0.0 or var_second <= 0.0:
        return float("nan")
    return cov / float(np.sqrt(var_first * var_second))


def spearman(score_ascending: np.ndarray, tau_ascending: np.ndarray, weights: np.ndarray | None = None) -> float:
    """Weighted Spearman correlation from the ascending orders of the score and of the true effect."""
    return weighted_correlation(
        weighted_midranks(score_ascending, weights), weighted_midranks(tau_ascending, weights), weights
    )


def expected_gain_curve(
    order: np.ndarray, tau: np.ndarray, shares: np.ndarray, weights: np.ndarray | None = None
) -> np.ndarray:
    """Expected incremental conversions per contact of the whole population when the top ``share`` is treated.

    ``order`` ranks the rows (highest first). The cumulative true effect is read at the weighted share of the ranking and
    interpolated linearly between rows. At share 1 it equals the mean true effect.
    """
    w = np.ones(order.shape[0]) if weights is None else weights[order]
    cumulative_weight = np.concatenate([[0.0], np.cumsum(w)])
    total = cumulative_weight[-1]
    cumulative_gain = np.concatenate([[0.0], np.cumsum(w * tau[order])]) / total
    return np.interp(shares, cumulative_weight / total, cumulative_gain)


def curve_area_over_random(curve: np.ndarray, shares: np.ndarray, total_gain: float) -> float:
    """Mean gap between a cumulative-gain curve and the random line ``share * total_gain``, origin included in the mean."""
    return float(np.sum(curve - shares * total_gain) / (shares.shape[0] + 1))


def qini_expected(
    order: np.ndarray, tau: np.ndarray, shares: np.ndarray, weights: np.ndarray | None = None
) -> float:
    curve = expected_gain_curve(order, tau, shares, weights)
    return curve_area_over_random(curve, shares, weighted_mean(tau, weights))


def auc_against_label(
    score_ascending: np.ndarray, positive: np.ndarray, weights: np.ndarray | None = None
) -> float:
    """Weighted AUC of the score for a boolean label; NaN when a class has no weight."""
    w = np.ones(score_ascending.shape[0]) if weights is None else weights
    ordered_w = w[score_ascending]
    ordered_pos = positive[score_ascending]
    negative_weight = np.where(ordered_pos, 0.0, ordered_w)
    positive_weight = np.where(ordered_pos, ordered_w, 0.0)
    total_positive, total_negative = float(positive_weight.sum()), float(negative_weight.sum())
    if total_positive <= 0.0 or total_negative <= 0.0:
        return float("nan")
    negatives_below = np.cumsum(negative_weight) - negative_weight
    return float(np.sum(positive_weight * negatives_below) / (total_positive * total_negative))
