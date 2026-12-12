"""crm_uplift learner block: X, DR and ensemble learners on tiny data with a known effect, the X formula with a constant
propensity, the DR cross-fitting by customer, isotonic tables, learner specs, the frozen tuned parameters, the spec-based
benchmark on the tiny export, and the tuning run with its access guard."""

from __future__ import annotations

from pathlib import Path
from typing import Any

import numpy as np
import pandas as pd
import pytest
import yaml
from scipy.stats import spearmanr

from parley_ml.features.crm import FEATURE_FIELDS
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift import crm_protocol
from parley_ml.uplift.benchmark import load_benchmark_settings, load_cell_result
from parley_ml.uplift.crm_generator import ARM_COLUMN, OUTCOME_COLUMN, TAU_COLUMN
from parley_ml.uplift.crm_panel import CUSTOMER_COLUMN
from parley_ml.uplift.crm_protocol import cross_fit, feature_matrix
from parley_ml.uplift.benchmark import run as run_benchmark
from parley_ml.uplift.calibration import fit_isotonic, table_from_json
from parley_ml.uplift.crm_generator import Cell
from parley_ml.uplift.crm_protocol import booster_settings
from parley_ml.uplift.data import SplitArrays
from parley_ml.serving.artifacts import UPLIFT_LEARNERS
from parley_ml.uplift.learners import (
    COMPONENTS,
    TUNABLE_PARAMS,
    CalibratedLearner,
    LearnerSpec,
    XLearner,
    cross_fitted_arm_predictions,
    dr_pseudo_outcome,
    internal_fold_ids,
    learner_spec,
    make_uplift_learner,
)
from parley_ml.uplift.test_access import AccessLogError
from parley_ml.uplift.tuned_params import load_tuned_params, tuned_params_text
from parley_ml.uplift.tuning import run as run_tuning

OUTCOME = "conversion"
CELL = Cell("linear", 0.03, "high", 0.50, "all")
EFFECT = 0.35


def _split(name: str, rows: int, seed: int) -> SplitArrays:
    """Randomized arm, baseline 0.5, true effect +0.35 when feature 0 is positive and -0.35 when it is not."""
    rng = np.random.default_rng(seed)
    features = rng.uniform(-1.0, 1.0, size=(rows, 3)).astype(np.float32)
    treatment = rng.integers(0, 2, size=rows).astype(np.int8)
    probability = np.clip(0.5 + treatment * EFFECT * np.sign(features[:, 0]), 0.02, 0.98)
    outcome = (rng.random(rows) < probability).astype(np.int8)
    return SplitArrays(
        name=name, features=features, treatment=treatment, labels={OUTCOME: outcome}, customers=np.arange(rows)
    )


def _settings(seed: int = 11) -> Any:
    params = {"objective": "binary:logistic", "eval_metric": "logloss", "tree_method": "hist", "max_bin": 256,
              "max_depth": 3, "eta": 0.3, "subsample": 0.8, "colsample_bytree": 0.8}
    regression = {"objective": "reg:squarederror", "eval_metric": "rmse"}
    return booster_settings(params, seed=seed, nthread=1, early_stopping_rounds=10, max_rounds=60, regression=regression)


@pytest.mark.parametrize("name", ["s_learner", "t_learner", "x_learner", "dr_learner", "ensemble"])
def test_each_learner_ranks_the_known_effect_by_sign_and_size(name: str) -> None:
    train, validation, test = _split("train", 3000, 1), _split("validation", 1000, 2), _split("test", 2000, 3)
    learner = make_uplift_learner(name, internal_folds=2 if name in ("dr_learner", "ensemble") else None)

    learner.fit(train, validation, OUTCOME, _settings())

    score = learner.score(test.features)
    true_effect = EFFECT * np.sign(test.features[:, 0])
    assert score[test.features[:, 0] > 0].mean() > 0.15
    assert score[test.features[:, 0] < 0].mean() < -0.15
    assert spearmanr(score, true_effect).correlation > 0.5


def test_the_x_uplift_weights_the_two_effect_models_by_the_constant_propensity() -> None:
    train, validation, test = _split("train", 2000, 4), _split("validation", 800, 5), _split("test", 500, 6)
    learner = XLearner()
    learner.fit(train, validation, OUTCOME, _settings())

    share = float(train.treatment.mean())
    assert learner.treated_share == pytest.approx(share)
    tau_treated, tau_control = learner.effects(test.features)
    assert learner.score(test.features) == pytest.approx(share * tau_control + (1.0 - share) * tau_treated)


def test_the_dr_pseudo_outcome_matches_the_doubly_robust_formula_with_a_constant_propensity() -> None:
    outcome, treatment = np.array([1.0, 1.0, 0.0, 0.0]), np.array([1, 0, 1, 0])
    mu1, mu0 = np.full(4, 0.6), np.full(4, 0.4)

    pseudo = dr_pseudo_outcome(outcome, treatment, mu1, mu0, propensity=0.5)

    # mu1 - mu0 = 0.2; treated rows add (y - mu1) / e, control rows subtract (y - mu0) / (1 - e)
    assert pseudo == pytest.approx([1.0, -1.0, -1.0, 1.0])


def test_dr_cross_fitting_never_scores_a_customer_with_arm_models_fit_on_that_customer() -> None:
    customers = np.repeat(np.arange(60), 4)  # four rows per customer: a customer's rows must share a fold
    rng = np.random.default_rng(7)
    split = SplitArrays(
        name="train",
        features=rng.normal(size=(customers.shape[0], 2)).astype(np.float32),
        treatment=rng.integers(0, 2, size=customers.shape[0]).astype(np.int8),
        labels={OUTCOME: rng.integers(0, 2, size=customers.shape[0]).astype(np.int8)},
        customers=customers,
    )
    training_rows: list[np.ndarray] = []

    def fit_arms(rows: np.ndarray) -> Any:
        training_rows.append(rows)
        return lambda features: (np.full(features.shape[0], 0.5), np.full(features.shape[0], 0.5))

    cross_fitted_arm_predictions(split, folds=5, seed=3, fit_arms=fit_arms)

    assert len(training_rows) == 5
    folds = internal_fold_ids(customers, 5, 3)
    assert set(np.unique(folds)) == set(range(5))
    for rows in training_rows:
        held = np.ones(customers.shape[0], dtype=bool)
        held[rows] = False
        assert set(customers[held]).isdisjoint(set(customers[rows]))


def test_an_isotonic_table_is_monotone_and_np_interp_reproduces_it() -> None:
    rng = np.random.default_rng(5)
    probability = rng.uniform(0.0, 1.0, size=600)
    labels = (rng.random(600) < probability**2).astype(np.int8)

    table = fit_isotonic(probability, labels)

    x, y = np.asarray(table.x), np.asarray(table.y)
    assert np.all(np.diff(x) > 0) and np.all(np.diff(y) >= 0)
    grid = np.linspace(0.0, 1.0, 201)
    applied = table.apply(grid)
    assert np.all(np.diff(applied) >= -1e-12)
    assert applied == pytest.approx(np.interp(grid, x, y))
    assert table.apply(x) == pytest.approx(y)
    assert table_from_json(table.to_json()).apply(grid) == pytest.approx(applied)


def test_only_the_s_and_t_learners_take_isotonic_calibration() -> None:
    spec = learner_spec({"id": "t_learner_isotonic", "learner": "t_learner", "calibration": "isotonic", "tuned": True})

    assert spec.calibrated and spec.tuned
    assert learner_spec("s_learner") == LearnerSpec(id="s_learner", learner="s_learner")
    with pytest.raises(ValueError, match="isotonic"):
        learner_spec({"id": "x_learner_isotonic", "learner": "x_learner", "calibration": "isotonic"})
    with pytest.raises(ValueError, match="served name"):  # a calibrated spec is served under its own name
        learner_spec({"id": "t_learner", "learner": "t_learner", "calibration": "isotonic"})
    assert isinstance(make_uplift_learner("t_learner_isotonic"), CalibratedLearner)
    assert set(UPLIFT_LEARNERS) >= {"s_learner_isotonic", "t_learner_isotonic"}


def test_the_tuned_parameters_file_round_trips_and_refuses_keys_that_are_not_tunable(tmp_path: Path) -> None:
    components = {name: {"max_depth": 4, "eta": 0.05} for name in COMPONENTS}
    path = tmp_path / "tuned.yaml"
    path.write_text(tuned_params_text(components, "a" * 64), encoding="utf-8", newline="\n")
    assert load_tuned_params(path) == components
    assert set(TUNABLE_PARAMS) >= {"max_depth", "eta"}

    raw = yaml.safe_load(path.read_text(encoding="utf-8"))
    raw["components"]["s"]["learning_rate"] = 0.1
    path.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    with pytest.raises(ValueError, match="non-tunable"):
        load_tuned_params(path)


def _protocol_frame(customers: int = 240, seed: int = 21) -> pd.DataFrame:
    """Two rows per customer in the frame layout of the protocol: features, arm, outcome, true effect and customer."""
    rng = np.random.default_rng(seed)
    rows = 2 * customers
    features = rng.normal(size=(rows, len(FEATURE_FIELDS)))
    arm = rng.integers(0, 2, size=rows)
    tau = 0.3 * np.sign(features[:, 0])
    outcome = (rng.random(rows) < np.clip(0.5 + arm * tau, 0.02, 0.98)).astype(np.int8)
    frame = pd.DataFrame(features, columns=list(FEATURE_FIELDS))
    frame[CUSTOMER_COLUMN] = [f"c{index // 2:04d}" for index in range(rows)]
    frame[ARM_COLUMN] = arm.astype(np.int8)
    frame[OUTCOME_COLUMN] = outcome
    frame[TAU_COLUMN] = tau
    return frame


def test_the_protocol_scores_x_and_dr_by_their_effect_models_and_s_and_t_by_the_arm_difference(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    """The bug this guards: scoring X and DR by mu1 - mu0 (the arm difference) instead of their effect models."""
    frame = _protocol_frame()
    specs = [
        learner_spec("s_learner"),
        learner_spec("t_learner"),
        learner_spec({"id": "x_learner", "learner": "x_learner"}),
        learner_spec({"id": "dr_learner", "learner": "dr_learner", "internal_folds": 2}),
    ]
    fitted: list[tuple[str, Any, np.ndarray]] = []
    original_fit = crm_protocol.fit_learner

    def recording_fit(spec: Any, fit_rows: pd.DataFrame, stop_rows: pd.DataFrame, settings: Any) -> Any:
        learner, rounds = original_fit(spec, fit_rows, stop_rows, settings)
        held = ~frame.index.isin(fit_rows.index) & ~frame.index.isin(stop_rows.index)
        fitted.append((spec.id, learner, held))
        return learner, rounds

    monkeypatch.setattr(crm_protocol, "fit_learner", recording_fit)
    result = cross_fit(frame, specs, _settings(), folds=3, validation_share=0.25, split_seed=5)

    assert {spec_id for spec_id, _, _ in fitted} == {spec.id for spec in specs}
    for spec_id, learner, held in fitted:
        uplift, p_treated, p_control = result[spec_id]
        held_rows = frame.loc[held]
        np.testing.assert_allclose(uplift[held], learner.score(feature_matrix(held_rows)), rtol=1e-5, atol=1e-6)
        arm_difference = p_treated[held] - p_control[held]
        if spec_id in ("x_learner", "dr_learner"):
            assert not np.allclose(uplift[held], arm_difference, atol=1e-3)
        else:
            # S and T: the score is the arm difference, so the earlier benchmark results (S, T) do not change.
            np.testing.assert_allclose(uplift[held], arm_difference, atol=1e-6)


def test_the_learner_block_benchmark_runs_every_spec_on_one_tiny_cell(tiny_setup: dict[str, Path]) -> None:
    root, config = tiny_setup["root"], tiny_setup["learners_benchmark"]
    settings = load_benchmark_settings(config, root)
    assert settings.learners == (
        "s_learner",
        "t_learner",
        "x_learner",
        "dr_learner",
        "ensemble",
        "s_learner_isotonic",
        "t_learner_isotonic",
    )
    assert all(spec.overrides for spec in settings.specs if spec.tuned)

    outcome = run_benchmark(config, root=root, only=[CELL.cell_id])

    assert outcome["cells"] == 1
    result = load_cell_result(settings, CELL)
    assert result is not None and set(result["learners"]) == set(settings.learners)
    for learner in settings.learners:
        assert set(result["learners"][learner]["metrics"]) >= set(settings.primary_metrics)


def test_tuning_writes_the_frozen_file_and_refuses_a_changed_config_or_an_unreproduced_rerun(
    tiny_setup: dict[str, Path], tmp_path: Path
) -> None:
    raw: dict[str, Any] = yaml.safe_load((ML_ROOT / "configs" / "crm_uplift_tuning.yaml").read_text(encoding="utf-8"))
    raw["generator_config"] = str(tiny_setup["generator"])
    raw["scenarios"]["product"] = False
    raw["scenarios"]["families"] = ["linear"]
    raw["repeats"] = 1
    raw["search"]["candidates"] = 1
    raw["learners"]["max_rounds"] = 40
    raw["learners"]["early_stopping_rounds"] = 5
    raw["learners"]["nthread"] = 1
    frozen = tmp_path / "tuned.yaml"
    raw["output"] = {
        "tuned_params": str(frozen),
        "test_access": str(tmp_path / "tuning_access.json"),
        "log": str(tmp_path / "tuning.log"),
    }
    config = tmp_path / "tuning.yaml"
    config.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")

    outcome = run_tuning(config, root=tiny_setup["root"])

    assert outcome["tuned_path"] == frozen and frozen.exists()
    assert set(load_tuned_params(frozen)) == set(COMPONENTS)
    with pytest.raises(AccessLogError, match="--reproduce"):
        run_tuning(config, root=tiny_setup["root"])

    raw["search"]["candidates"] = 2
    changed = tmp_path / "tuning_changed.yaml"
    changed.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    with pytest.raises(AccessLogError, match="different configuration"):
        run_tuning(changed, root=tiny_setup["root"], reproduce=True)
