"""Split arrays and the checksum error shared by the uplift learners and protocols."""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np


class SplitChecksumError(RuntimeError):
    """A parquet or split file differs from the checksum recorded in the ingest manifest."""


@dataclass(frozen=True)
class SplitArrays:
    name: str
    features: np.ndarray  # float32, shape (rows, features)
    treatment: np.ndarray  # int8
    labels: dict[str, np.ndarray]  # outcome name -> int8
    # Customer id per row. Needed only by learners that cross-fit inside a split (customer-level folds); None elsewhere.
    customers: np.ndarray | None = None

    @property
    def rows(self) -> int:
        return int(self.features.shape[0])

    def outcome(self, name: str) -> np.ndarray:
        return self.labels[name]
