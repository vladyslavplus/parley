"""Isotonic calibration of arm probabilities, stored as a monotone piecewise-linear table.

Training fits the isotonic map with scikit-learn; the stored table is two arrays (``x`` thresholds, ``y`` values) and
serving applies it with ``np.interp``, which reproduces scikit-learn's ``predict`` (linear interpolation between thresholds,
clipped at the ends). The fit uses the validation rows of one arm, the same rows that stop the boosters; that overlap is
small (a monotone map with few steps) and is documented in the benchmark report.

Experimental, and worse in the benchmark. Each per-arm map is a step function with tens of knots, fitted on about 1-3.5k
validation rows per arm. The uplift is the difference of two independently fitted step maps, so it carries quantization
noise of about 0.015-0.02 PEHE whatever the ATE. For the S-learner that noise replaces a small real contrast and destroys
the ranking. An independent check on i.i.d. synthetic data with these classes reproduced the pattern (control share 50 %:
T PEHE 0.048 to 0.061, S 0.028 to 0.049; Spearman S 0.95 to 0.65). The arms, rows, direction, clipping and serving parity
were checked and are correct; the loss comes from the estimator.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any

import numpy as np
from sklearn.isotonic import IsotonicRegression

ISOTONIC_X: str = "x"
ISOTONIC_Y: str = "y"


@dataclass(frozen=True)
class IsotonicTable:
    """Monotone non-decreasing map from a probability to a calibrated probability."""

    x: tuple[float, ...]
    y: tuple[float, ...]

    def apply(self, probability: np.ndarray) -> np.ndarray:
        return np.interp(np.asarray(probability, dtype=np.float64), np.asarray(self.x), np.asarray(self.y))

    def to_json(self) -> dict[str, list[float]]:
        return {ISOTONIC_X: list(self.x), ISOTONIC_Y: list(self.y)}


def fit_isotonic(probability: np.ndarray, labels: np.ndarray) -> IsotonicTable:
    """Isotonic map of predicted probabilities to observed 0/1 labels, clipped to [0, 1]."""
    values = np.asarray(probability, dtype=np.float64)
    observed = np.asarray(labels, dtype=np.float64)
    if values.shape[0] == 0 or values.shape != observed.shape:
        raise ValueError("isotonic calibration needs equal-length, non-empty probability and label vectors")
    model = IsotonicRegression(y_min=0.0, y_max=1.0, increasing=True, out_of_bounds="clip").fit(values, observed)
    return IsotonicTable(
        x=tuple(float(value) for value in model.X_thresholds_),
        y=tuple(float(value) for value in model.y_thresholds_),
    )


def table_from_json(payload: dict[str, Any]) -> IsotonicTable:
    """The table of a stored ``{"x": [...], "y": [...]}`` object. Refuses tables that are not monotone."""
    table = IsotonicTable(x=tuple(float(v) for v in payload[ISOTONIC_X]), y=tuple(float(v) for v in payload[ISOTONIC_Y]))
    if len(table.x) != len(table.y) or not table.x:
        raise ValueError("an isotonic table needs equal, non-empty x and y arrays")
    if np.any(np.diff(np.asarray(table.x)) <= 0.0) or np.any(np.diff(np.asarray(table.y)) < 0.0):
        raise ValueError("an isotonic table must have increasing x and non-decreasing y")
    return table
