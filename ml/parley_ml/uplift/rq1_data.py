"""Criteo rows of RQ1: checksum-verified loading of the fit splits and the test split, and seeded stratified row folds.

Rows are independent in this experiment (no customer id), so folds and holdouts are row-level. Strata are the treatment arm
times the outcome of the run, which keeps the treated share and the outcome rate of every fold close to the whole.
"""

from __future__ import annotations

import json
from dataclasses import dataclass
from typing import Final

import numpy as np
import polars as pl

from parley_ml.datasets.checksums import sha256_file
from parley_ml.datasets.criteo import CONVERSION, VISIT
from parley_ml.uplift.data import SplitArrays, SplitChecksumError
from parley_ml.uplift.rq1_config import Rq1Protocol

TRAIN: Final = "train"
VALIDATION: Final = "validation"
TEST: Final = "test"
FIT_SPLITS: Final[tuple[str, ...]] = (TRAIN, VALIDATION)
LABEL_COLUMNS: Final[dict[str, str]] = {"visit": VISIT, "conversion": CONVERSION}


class SplitAccessError(RuntimeError):
    """The test split is read only by the final step, after its access-log entry is written."""


@dataclass(frozen=True)
class Rq1Rows:
    """Rows of one set: float32 features, int8 treatment, int8 labels per outcome."""

    features: np.ndarray
    treatment: np.ndarray
    labels: dict[str, np.ndarray]

    @property
    def rows(self) -> int:
        return int(self.features.shape[0])

    def subset(self, indices: np.ndarray) -> Rq1Rows:
        return Rq1Rows(
            features=self.features[indices],
            treatment=self.treatment[indices],
            labels={name: values[indices] for name, values in self.labels.items()},
        )

    def as_split(self, name: str, outcome: str) -> SplitArrays:
        """The rows as a learner split for one outcome. Every row is its own customer: DR cross-fits row-level folds."""
        return SplitArrays(
            name=name,
            features=self.features,
            treatment=self.treatment,
            labels={outcome: self.labels[outcome]},
            customers=np.arange(self.rows, dtype=np.int64),
        )

    def treated_share(self) -> float:
        return float(np.mean(self.treatment == 1))


def concatenate(parts: list[Rq1Rows]) -> Rq1Rows:
    return Rq1Rows(
        features=np.concatenate([part.features for part in parts]),
        treatment=np.concatenate([part.treatment for part in parts]),
        labels={name: np.concatenate([part.labels[name] for part in parts]) for name in LABEL_COLUMNS},
    )


def read_rows(protocol: Rq1Protocol, names: tuple[str, ...], allow_test: bool = False) -> dict[str, Rq1Rows]:
    """Checksum-verified rows of the named splits. The test split needs ``allow_test`` (the final step only)."""
    if TEST in names and not allow_test:
        raise SplitAccessError("the test split is opened only by the final step, after its access-log entry is written")
    manifest = json.loads(protocol.manifest.read_text(encoding="utf-8"))
    if sha256_file(protocol.parquet) != manifest["parquet"]["sha256"]:
        raise SplitChecksumError(f"{protocol.parquet} differs from the manifest checksum")
    indices: dict[str, np.ndarray] = {}
    for name in names:
        info = manifest["split"]["files"][name]
        path = protocol.split_dir / info["file"]
        if sha256_file(path) != info["sha256"]:
            raise SplitChecksumError(f"{path} differs from the manifest checksum")
        indices[name] = np.load(path)
    columns = [*protocol.features, protocol.treatment, *LABEL_COLUMNS.values()]
    frame = pl.read_parquet(protocol.parquet, columns=columns)
    matrix = frame.select(list(protocol.features)).to_numpy().astype(np.float32, copy=False)
    treatment = frame[protocol.treatment].to_numpy().astype(np.int8, copy=False)
    labels = {name: frame[column].to_numpy().astype(np.int8, copy=False) for name, column in LABEL_COLUMNS.items()}
    return {
        name: Rq1Rows(
            features=matrix[rows],
            treatment=treatment[rows],
            labels={outcome: values[rows] for outcome, values in labels.items()},
        )
        for name, rows in indices.items()
    }


def outcome_strata(treatment: np.ndarray, label: np.ndarray) -> np.ndarray:
    """Stratum id of every row: treatment arm times the outcome of the run (0..3)."""
    return treatment.astype(np.int64) * 2 + label.astype(np.int64)


def stratified_folds(strata: np.ndarray, folds: int, seed: int) -> np.ndarray:
    """Fold id (0..folds-1) of every row. Inside each stratum the rows are dealt round-robin in a seeded order."""
    rng = np.random.default_rng(seed)
    fold = np.empty(strata.shape[0], dtype=np.int8)
    for value in np.unique(strata):
        members = np.flatnonzero(strata == value)
        order = members[rng.permutation(members.shape[0])]
        fold[order] = np.arange(members.shape[0]) % folds
    return fold


def stratified_holdout(strata: np.ndarray, share: float, seed: int) -> np.ndarray:
    """Boolean mask of a seeded stratified share of the rows (round(share * stratum size) rows per stratum)."""
    rng = np.random.default_rng(seed)
    mask = np.zeros(strata.shape[0], dtype=bool)
    for value in np.unique(strata):
        members = np.flatnonzero(strata == value)
        order = members[rng.permutation(members.shape[0])]
        mask[order[: round(share * members.shape[0])]] = True
    return mask
