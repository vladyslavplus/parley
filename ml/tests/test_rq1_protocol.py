"""RQ1 protocol checks on tiny synthetic rows: folds, repeat variance, the access log, the ensemble, resume and the report.

Nothing here reads the Criteo file. The configs are the real ones with the sizes shrunk (CPU, two folds, few rounds).
"""

from __future__ import annotations

import json
import re
from dataclasses import replace
from pathlib import Path

import numpy as np
import pytest
import yaml

from parley_ml.datasets.criteo import EXPOSURE
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift import rq1_protocol
from parley_ml.uplift.rq1_config import PROCEDURE_FILE, TUNED_COMPONENTS, ArtifactDirectoryError, Rq1Protocol, load_protocol, tuned_params_text, tuning_sha256
from parley_ml.uplift.rq1_data import TEST, Rq1Rows, SplitAccessError, outcome_strata, read_rows, stratified_folds, stratified_holdout
from parley_ml.uplift.rq1_learners import ensemble_triple, fit_learner, predict_triple
from parley_ml.evaluation import uplift as uplift_metrics
from parley_ml.uplift.learners import BoosterSettings, fit_booster
from parley_ml.uplift.rq1_metrics import evaluate_learners, metric_keys, repeat_difference
from parley_ml.uplift.rq1_protocol import FOLDS_FILE, check_procedure, check_test_access, open_test_access, run_cv, run_final, _complete_test_access
from parley_ml.uplift.rq1_report import render
from parley_ml.uplift.rq1_tuning import TuningDirectoryError, check_candidates_directory
from parley_ml.uplift.test_access import AccessLogError, append_attempt, code_sha256

SEED = 20270199
REAL_PROTOCOL = ML_ROOT / "configs" / "rq1_protocol.yaml"
REAL_TUNING = ML_ROOT / "configs" / "rq1_tuning.yaml"
FORBIDDEN_IDENTIFIER = re.compile(r"\b(S\d{2}|B\d|DC-\d+|DG-\d+)\b")  # backlog ids: never in tracked report output


def synthetic_rows(rows: int, seed: int) -> Rq1Rows:
    rng = np.random.default_rng(seed)
    features = rng.normal(size=(rows, 12)).astype(np.float32)
    treatment = (rng.random(rows) < 0.85).astype(np.int8)
    base = 1.0 / (1.0 + np.exp(-(0.5 * features[:, 0] - 2.0)))
    visit = (rng.random(rows) < np.clip(base + 0.1 * (features[:, 1] > 0) * treatment, 0.0, 1.0)).astype(np.int8)
    conversion = (visit * (rng.random(rows) < 0.3)).astype(np.int8)
    return Rq1Rows(features=features, treatment=treatment, labels={"visit": visit, "conversion": conversion})


def tiny_protocol(root: Path, dataset: dict | None = None, prior_logs: list[str] | None = None) -> Rq1Protocol:
    """The real protocol config copied under ``root`` with shrunk sizes, a tuned file that sets one override, and an artifact
    directory inside ``root``. ``dataset`` overrides dataset paths; ``prior_logs`` replaces the prior access logs."""
    raw = yaml.safe_load(REAL_PROTOCOL.read_text(encoding="utf-8"))
    if dataset:
        raw["dataset"].update(dataset)
    if prior_logs is not None:
        raw["prior_access_logs"] = prior_logs
    raw["learners"]["xgboost"].update({"device": "cpu", "max_depth": 2})
    raw["learners"].update({"nthread": 1, "max_rounds": 20, "early_stopping_rounds": 3, "internal_folds": 2})
    raw["cv"].update({"folds": 2, "repeats": 2})
    raw["evaluation"].update({"bootstrap_replicates": 4, "grid_points": 50, "metric_workers": 1})
    raw["outputs"]["artifacts_dir"] = "artifacts/rq1"
    raw["outputs"]["results_md"] = "results/rq1_protocol.md"
    raw["outputs"]["results_csv"] = "results/rq1_protocol_metrics.csv"
    raw["outputs"]["log"] = "artifacts/logs/rq1_protocol.log"
    configs = root / "configs"
    configs.mkdir(parents=True)
    (configs / "rq1_protocol.yaml").write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    (configs / "rq1_tuning.yaml").write_text(REAL_TUNING.read_text(encoding="utf-8"), encoding="utf-8")
    protocol = load_protocol(configs / "rq1_protocol.yaml", root=root)
    chosen = {outcome: {component: {} for component in TUNED_COMPONENTS} for outcome in protocol.outcomes}
    for outcome in protocol.outcomes:
        chosen[outcome]["s"] = {"max_depth": 3}
    (configs / "rq1_tuned_params.yaml").write_text(tuned_params_text(chosen, tuning_sha256(protocol)), encoding="utf-8")
    return protocol


@pytest.fixture(scope="module")
def tiny_run(tmp_path_factory: pytest.TempPathFactory) -> tuple[Rq1Protocol, Rq1Rows, Rq1Rows]:
    root = tmp_path_factory.mktemp("rq1")
    protocol = tiny_protocol(root)
    universe = synthetic_rows(600, SEED)
    test = synthetic_rows(300, SEED + 1)
    run_cv(protocol, universe=universe)
    run_final(protocol, reason="tiny synthetic run", universe=universe, test=test)
    return protocol, universe, test


def test_stratified_folds_partition_the_rows_and_stay_balanced() -> None:
    rows = synthetic_rows(20_000, SEED)
    strata = outcome_strata(rows.treatment, rows.labels["visit"])
    folds = stratified_folds(strata, 5, seed=SEED)
    assert set(np.unique(folds).tolist()) == {0, 1, 2, 3, 4}
    sizes = np.bincount(folds, minlength=5)
    assert sizes.sum() == rows.rows and sizes.max() - sizes.min() <= 4  # at most one row per stratum per fold
    overall = rows.treatment.mean()
    for fold in range(5):
        assert abs(rows.treatment[folds == fold].mean() - overall) < 0.01
    holdout = stratified_holdout(strata, 0.1, seed=SEED)
    assert abs(holdout.mean() - 0.1) < 0.001


def test_repeat_variation_enters_the_standard_error() -> None:
    zeros = np.zeros((3, 50))
    three_repeats = repeat_difference(np.array([0.0, 2.0, 4.0]), np.zeros(3), zeros, zeros)
    assert three_repeats["sampling_standard_error"] == 0.0
    assert three_repeats["standard_error"] == pytest.approx(np.sqrt(4.0 / 3.0))  # variance of the repeats over 3 repeats
    single = repeat_difference(np.array([1.5]), np.zeros(1), np.zeros((1, 50)), np.zeros((1, 50)))
    assert single["training_standard_error"] == 0.0


def test_access_log_refuses_a_second_completed_opening(tmp_path: Path) -> None:
    log_path = tmp_path / "test_access.json"
    first = open_test_access(log_path, "procedure-a", "first and only scoring")
    _complete_test_access(log_path, first)
    with pytest.raises(AccessLogError):
        check_test_access(log_path, "procedure-a")
    with pytest.raises(AccessLogError):
        open_test_access(log_path, "procedure-b", "a changed procedure")


def test_interrupted_opening_resumes_only_under_its_own_procedure(tmp_path: Path) -> None:
    log_path = tmp_path / "test_access.json"
    open_test_access(log_path, "procedure-a", "interrupted before scoring")
    check_test_access(log_path, "procedure-a")
    with pytest.raises(AccessLogError):
        check_test_access(log_path, "procedure-b")


def test_test_split_is_not_readable_outside_the_final_step() -> None:
    protocol = load_protocol(REAL_PROTOCOL)
    with pytest.raises(SplitAccessError):
        read_rows(protocol, (TEST,))


def test_ensemble_from_members_equals_the_ensemble_learner() -> None:
    protocol = load_protocol(REAL_PROTOCOL)
    protocol = replace(
        protocol,
        xgboost={**protocol.xgboost, "device": "cpu", "max_depth": 2},
        nthread=1,
        max_rounds=15,
        early_stopping_rounds=3,
        internal_folds=2,
    )
    rows = synthetic_rows(500, SEED)
    train = rows.subset(np.arange(0, 350)).as_split("train", "visit")
    stop = rows.subset(np.arange(350, 500)).as_split("stop", "visit")
    evaluation = synthetic_rows(120, SEED + 2).features
    overrides = {"s": {"max_depth": 3}}
    members = []
    for name in protocol.ensemble_members:
        learner = fit_learner(name, overrides, protocol, train, stop, "visit", seed=SEED)
        members.append(predict_triple(learner, evaluation))
    from_members = ensemble_triple(members)
    ensemble = fit_learner(protocol.ensemble_id, overrides, protocol, train, stop, "visit", seed=SEED)
    expected = predict_triple(ensemble, evaluation)  # (score, predict_arms) of the EnsembleLearner
    for got, want in zip(from_members, expected, strict=True):
        np.testing.assert_allclose(got, want, rtol=1e-5, atol=1e-6)


def test_cv_resume_skips_finished_units(tiny_run, monkeypatch: pytest.MonkeyPatch) -> None:
    protocol, universe, _ = tiny_run
    calls: list[str] = []
    real_fit = rq1_protocol.fit_learner

    def counting_fit(*args, **kwargs):
        calls.append(args[0])
        return real_fit(*args, **kwargs)

    monkeypatch.setattr(rq1_protocol, "fit_learner", counting_fit)
    run_cv(protocol, universe=universe)
    assert calls == []


def test_render_rebuilds_the_report_from_stored_results_without_an_access_write(tiny_run) -> None:
    protocol, _, _ = tiny_run
    access_before = protocol.access_log.read_bytes()
    protocol.results_md.unlink(missing_ok=True)
    render(protocol)
    assert protocol.access_log.read_bytes() == access_before
    report = protocol.results_md.read_text(encoding="utf-8")
    assert "Test split (confirmatory): visit" in report and "Paired differences, test, visit" in report
    assert "- Test split: first opening under this procedure." in report  # the tiny run has one recorded opening
    assert protocol.results_csv.exists()
    for text in (report, protocol.results_csv.read_text(encoding="utf-8")):
        assert FORBIDDEN_IDENTIFIER.search(text) is None
        assert "coursework" not in text.lower()
        assert "docs/ignored" not in text


def test_feature_guard_refuses_a_label_or_exposure_column(tmp_path: Path) -> None:
    raw = yaml.safe_load(REAL_PROTOCOL.read_text(encoding="utf-8"))
    raw["features"] = [*raw["features"], EXPOSURE]
    path = tmp_path / "rq1_protocol.yaml"
    path.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    with pytest.raises(ValueError, match=EXPOSURE):
        load_protocol(path, root=ML_ROOT)


def test_fused_curve_metrics_equal_the_separate_functions() -> None:
    rng = np.random.default_rng(SEED)
    size = 400
    scores = rng.integers(0, 25, size).astype(float)  # heavy ties
    treatment = (rng.random(size) < 0.6).astype(float)
    outcome = (rng.random(size) < 0.2).astype(float)
    weights = rng.poisson(1.0, size).astype(float)
    sample = uplift_metrics.rank_sample(scores, treatment, outcome)
    for case in (None, weights):
        fused = uplift_metrics.curve_metrics(sample, 100, 0.1, case)
        np.testing.assert_allclose(fused["qini_coefficient"], uplift_metrics.qini_coefficient(sample, 100, case), rtol=1e-12)
        np.testing.assert_allclose(fused["auuc"], uplift_metrics.auuc(sample, 100, case), rtol=1e-12)
        np.testing.assert_allclose(fused["uplift_at_k"], uplift_metrics.uplift_at_k(sample, 0.1, case), rtol=1e-12)


def test_parallel_metric_draws_equal_serial_draws() -> None:
    protocol = load_protocol(REAL_PROTOCOL)
    rng = np.random.default_rng(SEED)
    size = 600
    treatment = (rng.random(size) < 0.7).astype(np.int8)
    outcome = (rng.random(size) < 0.3).astype(np.int8)
    triples = {
        name: (rng.random(size), rng.uniform(0.05, 0.95, size), rng.uniform(0.05, 0.95, size))
        for name in ("response", "s_learner", "dr_learner")
    }
    serial = evaluate_learners(protocol, triples, treatment, outcome, 0.7, replicates=4, seed=SEED, workers=1)
    parallel = evaluate_learners(protocol, triples, treatment, outcome, 0.7, replicates=4, seed=SEED, workers=2)
    for name in triples:
        for key in metric_keys(protocol):
            np.testing.assert_array_equal(np.asarray([serial[name].point[key]]), np.asarray([parallel[name].point[key]]))
            np.testing.assert_array_equal(serial[name].draws[key], parallel[name].draws[key])
    assert serial["response"].deciles is None and parallel["response"].deciles is None
    assert np.isnan(parallel["response"].point["calibration_mae"])


def test_candidates_directory_refuses_candidates_of_another_tuning(tmp_path: Path) -> None:
    directory = tmp_path / "tuning"
    check_candidates_directory(directory, "a" * 64)
    check_candidates_directory(directory, "a" * 64)
    with pytest.raises(TuningDirectoryError):
        check_candidates_directory(directory, "b" * 64)
    (directory / PROCEDURE_FILE).write_text(json.dumps({"tuning_sha256": "a" * 64, "code_sha256": "0" * 64}), encoding="utf-8")
    with pytest.raises(TuningDirectoryError, match="code changed"):
        check_candidates_directory(directory, "a" * 64)


def test_booster_reports_when_the_round_cap_sets_the_rounds() -> None:
    rng = np.random.default_rng(SEED)
    features = rng.normal(size=(500, 4)).astype(np.float32)
    signal = (features[:, 0] > 0).astype(np.float32)
    noise = rng.integers(0, 2, 500).astype(np.float32)
    params = {"objective": "binary:logistic", "eval_metric": "logloss", "tree_method": "hist", "device": "cpu",
              "max_bin": 256, "max_depth": 2, "eta": 0.3, "seed": 1, "nthread": 1}
    capped = fit_booster(features[:300], signal[:300], features[300:], signal[300:],
                         BoosterSettings(params=params, early_stopping_rounds=50, max_rounds=2))
    assert capped.rounds == 2 and capped.hit_max_rounds
    stopped = fit_booster(features[:300], noise[:300], features[300:], noise[300:],
                          BoosterSettings(params=params, early_stopping_rounds=5, max_rounds=500))
    assert stopped.rounds < 500 and not stopped.hit_max_rounds
    # Early stopping does not fire (patience 50 > cap 10), the cap is reached, and the best iteration is before the last round:
    # the cap is still flagged, because every allowed round was built.
    uncaught = fit_booster(features[:300], noise[:300], features[300:], noise[300:],
                           BoosterSettings(params=params, early_stopping_rounds=50, max_rounds=10))
    assert uncaught.booster.num_boosted_rounds() == 10
    assert uncaught.rounds < 9, "the fixture must end with the best iteration before max_rounds - 1"
    assert uncaught.hit_max_rounds


def test_tuned_file_of_another_config_stops_before_any_fit(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    protocol = tiny_protocol(tmp_path / "stale")
    text = protocol.tuned_path.read_text(encoding="utf-8")
    protocol.tuned_path.write_text(text.replace(tuning_sha256(protocol), "a" * 64), encoding="utf-8")

    def no_fit(*args: object, **kwargs: object) -> None:
        raise AssertionError("a fit ran before the tuned file was checked")

    monkeypatch.setattr(rq1_protocol, "fit_learner", no_fit)
    with pytest.raises(ValueError, match="another protocol or tuning config"):
        run_cv(protocol, universe=synthetic_rows(200, SEED + 4))


def test_artifact_directory_refuses_changed_code(tmp_path: Path) -> None:
    directory = tmp_path / "cv"
    check_procedure(directory, "p" * 64)
    recorded = json.loads((directory / PROCEDURE_FILE).read_text(encoding="utf-8"))
    assert recorded["code_sha256"] == code_sha256() and recorded["procedure_sha256"] == "p" * 64
    check_procedure(directory, "p" * 64)  # same config and same code: accepted
    (directory / PROCEDURE_FILE).write_text(json.dumps({"procedure_sha256": "p" * 64, "code_sha256": "0" * 64}), encoding="utf-8")
    with pytest.raises(ArtifactDirectoryError, match="code changed since this directory was started"):
        check_procedure(directory, "p" * 64)


def test_report_counts_prior_openings_and_claims_no_single_scoring(tiny_run, tmp_path: Path) -> None:
    protocol, _, _ = tiny_run
    prior = tmp_path / "prior_test_access.json"
    append_attempt(prior, {"mode": "final", "opened_test_split": True, "outcome": "completed"})
    append_attempt(prior, {"mode": "reproduce", "opened_test_split": True, "outcome": "completed"})
    append_attempt(prior, {"mode": "fit", "opened_test_split": True})
    before = protocol.access_log.read_bytes()
    prior_protocol = replace(protocol, prior_access_logs=(prior, tmp_path / "missing.json"))
    render(prior_protocol)
    report = prior_protocol.results_md.read_text(encoding="utf-8")
    assert "had 3 prior openings" in report
    assert "missing.json: missing, 0 openings" in report
    assert "scored once" not in report
    assert protocol.access_log.read_bytes() == before


def test_failed_command_is_logged_and_reraised(tmp_path: Path) -> None:
    root = tmp_path / "failing"
    (root / "data").mkdir(parents=True)
    (root / "data" / "manifest.json").write_text(json.dumps({"parquet": {"sha256": "0"}, "split": {"files": {}}}), encoding="utf-8")
    protocol = tiny_protocol(root, dataset={"manifest": "data/manifest.json", "parquet": "data/missing.parquet"})
    assert protocol.tuned_path.exists()
    with pytest.raises(FileNotFoundError):
        rq1_protocol.main(["cv", "--config", "configs/rq1_protocol.yaml"], root=root)
    log_text = (root / "artifacts" / "logs" / "rq1_protocol.log").read_text(encoding="utf-8")
    assert "FAILED cv: FileNotFoundError" in log_text
    assert "Traceback" in log_text


def test_training_rows_never_include_the_held_out_fold(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    protocol = tiny_protocol(tmp_path / "leak")
    base = synthetic_rows(400, SEED + 3)
    ids = np.arange(400, dtype=np.float32)
    features = base.features.copy()
    features[:, 0] = ids  # a unique id in the first column identifies every row
    universe = Rq1Rows(features=features, treatment=base.treatment, labels=base.labels)
    recorded: list[set[float]] = []
    real_fit = rq1_protocol.fit_learner

    def recording_fit(name, overrides, protocol_, train, stop, outcome, seed):  # type: ignore[no-untyped-def]
        recorded.append({float(value) for value in train.features[:, 0]} | {float(value) for value in stop.features[:, 0]})
        return real_fit(name, overrides, protocol_, train, stop, outcome, seed=seed)

    monkeypatch.setattr(rq1_protocol, "fit_learner", recording_fit)
    run_cv(protocol, universe=universe)
    learners = len(protocol.fitted)
    assert len(recorded) == len(protocol.outcomes) * protocol.cv_repeats * protocol.cv_folds * learners
    for index, fit_rows in enumerate(recorded):
        block = index // learners  # calls come in order: outcome, repeat, fold, then the learners
        fold = block % protocol.cv_folds
        repeat = (block // protocol.cv_folds) % protocol.cv_repeats
        outcome = protocol.outcomes[block // (protocol.cv_folds * protocol.cv_repeats)]
        folds = np.load(protocol.cv_dir / outcome / f"repeat_{repeat}" / FOLDS_FILE)
        held = {float(value) for value in ids[folds == fold]}
        assert not (fit_rows & held)
        assert len(fit_rows) + len(held) == 400
