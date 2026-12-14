"""Fast CPU checks for the uplift learners (no Criteo data needed)."""

from __future__ import annotations

import numpy as np
import pytest

from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import LEARNERS, BoosterSettings, causalml_reference

SEED = 20261112


def _params(max_depth: int = 3) -> dict:
    return {
        "objective": "binary:logistic",
        "eval_metric": "logloss",
        "tree_method": "hist",
        "device": "cpu",
        "max_bin": 256,
        "max_depth": max_depth,
        "eta": 0.1,
        "seed": SEED,
    }


def _synthetic(rows: int, seed: int) -> tuple[SplitArrays, np.ndarray]:
    rng = np.random.default_rng(seed)
    features = rng.normal(size=(rows, 12)).astype(np.float32)
    treatment = rng.integers(0, 2, rows).astype(np.int8)
    base = 1.0 / (1.0 + np.exp(-(0.6 * features[:, 0] - 1.4)))
    effect = 0.15 * (features[:, 1] > 0) * treatment
    outcome = (rng.random(rows) < np.clip(base + effect, 0, 1)).astype(np.int8)
    split = SplitArrays(name="train", features=features, treatment=treatment, labels={"visit": outcome, "conversion": outcome})
    return split, features


@pytest.mark.parametrize("family", ["t", "s"])
def test_native_learners_match_causalml_at_fixed_rounds(family: str) -> None:
    train, _ = _synthetic(3000, seed=1)
    evaluation, eval_features = _synthetic(500, seed=2)
    params = _params()
    rounds = 15
    settings = BoosterSettings(params=params, early_stopping_rounds=None, max_rounds=rounds)

    learner = LEARNERS[family]()
    learner.fit(train, evaluation, "visit", settings)
    ours = learner.score(eval_features)
    reference = causalml_reference(family, train, "visit", eval_features, params, rounds=rounds)

    np.testing.assert_allclose(ours, reference, rtol=1e-5, atol=1e-6)


def test_early_stopping_keeps_rounds_up_to_the_best_iteration() -> None:
    train, _ = _synthetic(3000, seed=3)
    validation, _ = _synthetic(1000, seed=4)
    settings = BoosterSettings(params=_params(max_depth=2), early_stopping_rounds=5, max_rounds=300)

    learner = LEARNERS["response"]()
    rounds = learner.fit(train, validation, "visit", settings)

    kept = rounds["response"]
    assert 1 <= kept <= 300
    assert learner.models["response"].booster.num_boosted_rounds() >= kept


def test_fits_are_reproducible_with_a_fixed_seed() -> None:
    train, _ = _synthetic(2000, seed=5)
    validation, eval_features = _synthetic(400, seed=6)
    settings = BoosterSettings(params=_params(), early_stopping_rounds=10, max_rounds=60)

    first = LEARNERS["t"]()
    first.fit(train, validation, "visit", settings)
    second = LEARNERS["t"]()
    second.fit(train, validation, "visit", settings)

    np.testing.assert_array_equal(first.score(eval_features), second.score(eval_features))
