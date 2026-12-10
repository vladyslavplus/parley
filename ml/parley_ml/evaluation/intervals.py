"""Percentile interval of bootstrap replicates, shared by the CLV and uplift evaluations."""

from __future__ import annotations

from typing import Final

import numpy as np

CI_LOW_PERCENT: Final = 2.5
CI_HIGH_PERCENT: Final = 97.5


def interval(values: np.ndarray) -> tuple[float, float]:
    """Percentile interval at 95 %, ignoring non-finite replicates."""
    finite = values[np.isfinite(values)]
    if finite.size == 0:
        return float("nan"), float("nan")
    return float(np.percentile(finite, CI_LOW_PERCENT)), float(np.percentile(finite, CI_HIGH_PERCENT))
