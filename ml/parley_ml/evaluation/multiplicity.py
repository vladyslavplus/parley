"""Multiplicity control for the pre-registered primary comparisons."""

from __future__ import annotations

from collections.abc import Sequence
from math import erfc, sqrt

import numpy as np


def holm_adjust(p_values: Sequence[float]) -> list[float]:
    """Holm step-down adjusted p-values, returned in the input order (monotone, capped at 1)."""
    count = len(p_values)
    order = np.argsort(p_values, kind="stable")
    adjusted = np.empty(count)
    running = 0.0
    for rank, index in enumerate(order):
        running = max(running, (count - rank) * p_values[index])
        adjusted[index] = min(1.0, running)
    return [float(value) for value in adjusted]


def normal_two_sided_p(estimate: float, standard_error: float) -> float:
    """Two-sided p-value of ``estimate / standard_error`` against a standard normal (bootstrap standard error)."""
    if not standard_error > 0.0 or not np.isfinite(estimate):
        return float("nan")
    return float(erfc(abs(estimate) / standard_error / sqrt(2.0)))
