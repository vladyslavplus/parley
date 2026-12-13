"""RQ1 learners: construction with the tuned overrides, the (score, arm, arm) prediction of a learner, the ensemble of member
predictions, and the saved final models.

The ensemble is never fitted again: it is the mean of the member predictions of the same fits, which is the same function as
``EnsembleLearner`` with identical settings and seeds (tests/test_rq1_protocol.py checks that).
"""

from __future__ import annotations

import json
import os
from collections.abc import Mapping, Sequence
from pathlib import Path
from typing import Any, Final

import numpy as np
import xgboost as xgb

from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import BoosterSettings, FittedBooster, ResponseLearner, UpliftLearner, make_uplift_learner
from parley_ml.uplift.rq1_config import RESPONSE_LEARNER, Rq1Protocol

META_FILE: Final = "meta.json"
PredictionTriple = tuple[np.ndarray, np.ndarray, np.ndarray]  # (score, predicted arm 1, predicted arm 0), float64

# Learner name of each tuned component's learner (component names are in rq1_config.TUNED_COMPONENTS).
LEARNER_OF_COMPONENT: Final[Mapping[str, str]] = {
    "response": RESPONSE_LEARNER,
    "s": "s_learner",
    "t": "t_learner",
    "x_outcome": "x_learner",
    "x_effect": "x_learner",
    "dr_outcome": "dr_learner",
    "dr_effect": "dr_learner",
}


def booster_settings(protocol: Rq1Protocol, seed: int) -> BoosterSettings:
    return BoosterSettings(
        params={**protocol.xgboost, "seed": seed, "nthread": protocol.nthread},
        early_stopping_rounds=protocol.early_stopping_rounds,
        max_rounds=protocol.max_rounds,
        regression=dict(protocol.regression),
    )


def build_learner(name: str, overrides: Mapping[str, Mapping[str, Any]], protocol: Rq1Protocol) -> ResponseLearner | UpliftLearner:
    """A fresh, unfitted learner. ``overrides`` maps component names to tuned values; each learner reads its own components."""
    if name == RESPONSE_LEARNER:
        return ResponseLearner(overrides)
    return make_uplift_learner(name, overrides, protocol.internal_folds)


def predict_triple(learner: ResponseLearner | UpliftLearner, features: np.ndarray) -> PredictionTriple:
    """(score, predicted arm 1, predicted arm 0) of a fitted learner. The score is its own uplift (the response for the
    response model)."""
    score = np.asarray(learner.score(features), dtype=np.float64)
    treated, control = learner.predict_arms(features)
    return score, np.asarray(treated, dtype=np.float64), np.asarray(control, dtype=np.float64)


def ensemble_triple(members: Sequence[PredictionTriple]) -> PredictionTriple:
    """The ensemble of member predictions: the mean of every component. Equal to ``EnsembleLearner`` on the same fits."""
    if not members:
        raise ValueError("the ensemble needs at least one member")
    return tuple(np.mean([member[index] for member in members], axis=0) for index in range(3))  # type: ignore[return-value]


def fit_learner(
    name: str,
    overrides: Mapping[str, Mapping[str, Any]],
    protocol: Rq1Protocol,
    train: SplitArrays,
    stop: SplitArrays,
    outcome: str,
    seed: int,
) -> ResponseLearner | UpliftLearner:
    learner = build_learner(name, overrides, protocol)
    learner.fit(train, stop, outcome, booster_settings(protocol, seed))
    return learner


def save_learner(learner: ResponseLearner | UpliftLearner, directory: Path) -> None:
    """Boosters as UBJ files and a meta file written last; the meta file marks the directory complete."""
    directory.mkdir(parents=True, exist_ok=True)
    models: dict[str, dict[str, Any]] = {}
    for key, fitted in learner.models.items():
        file_name = f"{key}.ubj"
        fitted.booster.save_model(str(directory / file_name))
        models[key] = {"file": file_name, "rounds": fitted.rounds, "hit_max_rounds": fitted.hit_max_rounds}
    treated_share = getattr(learner, "treated_share", None)
    meta = {"learner": learner.family, "models": models, "treated_share": treated_share}
    write_text_atomic(directory / META_FILE, json.dumps(meta, indent=2, sort_keys=True) + "\n")


def load_learner(name: str, overrides: Mapping[str, Mapping[str, Any]], protocol: Rq1Protocol, directory: Path) -> ResponseLearner | UpliftLearner:
    meta = json.loads((directory / META_FILE).read_text(encoding="utf-8"))
    learner = build_learner(name, overrides, protocol)
    learner.models = {}
    for key, entry in meta["models"].items():
        booster = xgb.Booster()
        booster.load_model(str(directory / entry["file"]))
        learner.models[key] = FittedBooster(
            booster=booster, rounds=int(entry["rounds"]), hit_max_rounds=bool(entry["hit_max_rounds"])
        )
    if meta["treated_share"] is not None:
        learner.treated_share = float(meta["treated_share"])  # type: ignore[attr-defined]
    return learner


def is_saved(directory: Path) -> bool:
    return (directory / META_FILE).exists()


def rounds_of(learner: ResponseLearner | UpliftLearner) -> dict[str, int]:
    return {key: fitted.rounds for key, fitted in learner.models.items()}


def capped_boosters(learner: ResponseLearner | UpliftLearner) -> list[str]:
    """Booster keys whose early stopping did not fire before max_rounds (their rounds are set by the cap, not the data)."""
    return [key for key, fitted in learner.models.items() if fitted.hit_max_rounds]


def write_text_atomic(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(text, encoding="utf-8", newline="\n")
    os.replace(temporary, path)
