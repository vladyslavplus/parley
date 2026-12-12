"""Serving predictions equal the training learner they were exported from, for every served uplift learner.

Each learner is fitted on a tiny synthetic split, written the way the training run writes an artifact (component boosters
sliced to their rounds, isotonic tables, ``treated_share``, ensemble ``members``), loaded through the registry, and scored
on fresh rows. The serving uplift and arm probabilities must equal the training ``score`` and ``predict_arms``.
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any

import numpy as np
import pytest

from parley_ml.datasets.checksums import sha256_file, write_json
from parley_ml.serving.artifacts import (
    CODE_MANIFEST_INVALID,
    MANIFEST_FILE,
    MANIFEST_SCHEMA_VERSION,
    UPLIFT_CALIBRATION_FILE,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_FILES,
    UPLIFT_LEARNER_X,
    UPLIFT_LEARNERS,
    UpliftPayload,
    load_registry,
)
from parley_ml.serving.scoring import UPLIFT_FEATURE_ORDER, predict_uplift
from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import BOOSTER_FILE_BY_KEY, BoosterSettings, CalibratedLearner, make_uplift_learner

OUTCOME = "conversion"
ATOL = 1e-6
ROUNDS = 6
SEED = 17
INTERNAL_FOLDS = 2
SEGMENT_RULES = {
    "do_not_disturb_uplift_below": -1.0,
    "persuadable_uplift_at_least": 0.1,
    "sure_thing_control_rate_at_least": 0.5,
}


def _settings() -> BoosterSettings:
    return BoosterSettings(
        params={
            "objective": "binary:logistic",
            "eval_metric": "logloss",
            "tree_method": "hist",
            "device": "cpu",
            "max_bin": 256,
            "max_depth": 3,
            "eta": 0.3,
            "seed": SEED,
            "nthread": 1,
        },
        early_stopping_rounds=None,
        max_rounds=ROUNDS,
        regression={"objective": "reg:squarederror", "eval_metric": "rmse"},
    )


def _split(rows: int, seed: int, name: str) -> SplitArrays:
    rng = np.random.default_rng(seed)
    features = (rng.random((rows, len(UPLIFT_FEATURE_ORDER))) * 5).astype(np.float32)
    treatment = rng.integers(0, 2, rows).astype(np.int8)
    base = 0.2 + 0.4 * (features[:, 0] > 2.5)
    effect = 0.25 * (features[:, 1] > 2.5) * treatment
    outcome = (rng.random(rows) < np.clip(base + effect, 0.0, 1.0)).astype(np.int8)
    customers = rng.integers(0, 40, rows)
    return SplitArrays(name=name, features=features, treatment=treatment, labels={OUTCOME: outcome}, customers=customers)


def _write_artifact(root: Path, learner_name: str, learner: Any) -> str:
    """Writes one artifact directory the way the training run does and returns its version."""
    version = f"crm_uplift-parity-{learner_name}"
    directory = root / version
    directory.mkdir(parents=True)
    files: dict[str, str] = {}
    for key, fitted in learner.models.items():
        path = directory / BOOSTER_FILE_BY_KEY[key]
        fitted.booster[: fitted.rounds].save_model(path)
        files[BOOSTER_FILE_BY_KEY[key]] = sha256_file(path)
    if isinstance(learner, CalibratedLearner):
        path = directory / UPLIFT_CALIBRATION_FILE
        write_json(path, {arm: table.to_json() for arm, table in learner.tables.items()})
        files[UPLIFT_CALIBRATION_FILE] = sha256_file(path)
    assert set(files) == set(UPLIFT_LEARNER_FILES[learner_name])
    manifest: dict[str, Any] = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "model_name": "crm_uplift",
        "version": version,
        "kind": "uplift",
        "feature_schema_version": 1,
        "provenance": "semi_synthetic",
        "trained_at": "2029-06-01T00:00:00+00:00",
        "learner": learner_name,
        "feature_order": list(UPLIFT_FEATURE_ORDER),
        "segment_rules": SEGMENT_RULES,
        "metrics": {},
        "files": files,
    }
    treated_share = getattr(learner, "treated_share", None)
    if treated_share is not None:
        manifest["treated_share"] = treated_share
    if learner_name == UPLIFT_LEARNER_ENSEMBLE:
        manifest["members"] = [member.family for member in learner.members]
    (directory / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")
    return version


@pytest.mark.parametrize("learner_name", UPLIFT_LEARNERS)
def test_serving_predictions_equal_the_training_learner(tmp_path: Path, learner_name: str) -> None:
    learner = make_uplift_learner(learner_name, internal_folds=INTERNAL_FOLDS)
    learner.fit(_split(300, 1, "train"), _split(150, 2, "validation"), OUTCOME, _settings())
    root = tmp_path / "models"
    root.mkdir()
    version = _write_artifact(root, learner_name, learner)

    entry = load_registry(root).find(version)

    assert entry is not None
    assert entry.available, entry.error_code
    assert entry.learner == learner_name
    payload = entry.payload
    assert isinstance(payload, UpliftPayload)
    probe = _split(64, 3, "probe").features
    uplift, p_treated, p_control = predict_uplift(payload, probe)
    expected_treated, expected_control = learner.predict_arms(probe)
    np.testing.assert_allclose(p_treated, expected_treated, atol=ATOL)
    np.testing.assert_allclose(p_control, expected_control, atol=ATOL)
    np.testing.assert_allclose(uplift, learner.score(probe), atol=ATOL)


def test_an_x_learner_manifest_without_its_treated_share_is_refused(tmp_path: Path) -> None:
    learner = make_uplift_learner(UPLIFT_LEARNER_X)
    learner.fit(_split(300, 1, "train"), _split(150, 2, "validation"), OUTCOME, _settings())
    root = tmp_path / "models"
    root.mkdir()
    version = _write_artifact(root, UPLIFT_LEARNER_X, learner)
    manifest_path = root / version / MANIFEST_FILE
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest.pop("treated_share")
    manifest_path.write_text(json.dumps(manifest), encoding="utf-8")

    entry = load_registry(root).find(version)

    assert entry is not None
    assert entry.available is False
    assert entry.error_code == CODE_MANIFEST_INVALID
