"""crm_uplift product model: customer-level splits, a fast training run per learner on a tiny export, the evaluation file of
the contract, served predictions that match each artifact, the test-access guard, report honesty and byte-identical reruns."""

from __future__ import annotations

import hashlib
import json
from pathlib import Path
from typing import Any

import numpy as np
import pytest
import xgboost as xgb
from fastapi.testclient import TestClient

from parley_ml.features.crm import FEATURE_FIELDS
from parley_ml.serving.artifacts import (
    EVALUATION_FILE,
    MANIFEST_FILE,
    UPLIFT_CONTROL_FILE,
    UPLIFT_CALIBRATION_FILE,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_FILES,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_S_ISOTONIC,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_X,
    UPLIFT_MODEL_FILE,
    UPLIFT_TREATED_FILE,
    load_registry,
)
from parley_ml.serving.schemas import EVALUATION_METRIC_KEYS, ModelEvaluation
from parley_ml.serving.service import create_app
from parley_ml.serving.settings import ML_ROOT, ServiceSettings, ServingConfig
from parley_ml.serving.stub import write_stub_uplift
from parley_ml.uplift.crm_generator import build_scenario, load_or_build_base, with_outcomes
from parley_ml.uplift.test_access import AccessLogError, check_access, hash_files
from parley_ml.uplift.train_crm_demo import (
    DND_DISABLED_THRESHOLD,
    SEGMENT_LABELS,
    SERVED_DEFAULT_NOTE,
    SPLITS,
    assign_splits,
    choose_segment_rules,
    load_train_settings,
    macro_f1,
    run,
)

KEY = "test-key-not-a-secret"
LEARNERS = (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T)  # the two whose serving path is checked against the saved boosters
TRAINED = (
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_X,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_S_ISOTONIC,
)  # every tiny artifact


@pytest.fixture(scope="module")
def trained(tiny_setup: dict[str, Path]) -> dict[str, Any]:
    root = tiny_setup["root"]
    results = run(tiny_setup["demo"], root=root)
    return {**tiny_setup, "results": results}


def test_the_real_demo_config_trains_the_product_scenario_with_the_learner_block_settings() -> None:
    settings = load_train_settings(ML_ROOT / "configs" / "crm_uplift_demo.yaml")

    assert [spec.id for spec in settings.specs] == [
        "s_learner",
        "t_learner",
        "x_learner",
        "dr_learner",
        "ensemble",
        "s_learner_isotonic",
        "t_learner_isotonic",
    ]
    assert settings.benchmark.generator.product.family == "mixed_sign"
    assert settings.test_access_path("t_learner").name == "crm_uplift_product_learners_test_access_t_learner.json"
    tuned = ML_ROOT / "configs" / "crm_uplift_tuned_params.yaml"
    assert settings.config_sha256 == hash_files(
        ML_ROOT / "configs" / "crm_uplift_demo.yaml",
        ML_ROOT / "configs" / "crm_uplift_learners_benchmark.yaml",
        ML_ROOT / "configs" / "crm_uplift_generator.yaml",
        *([tuned] if tuned.exists() else []),
    )


def test_splits_are_by_customer_and_the_test_customers_do_not_move_with_the_split_seed(trained: dict[str, Any]) -> None:
    settings = load_train_settings(trained["demo"], trained["root"])
    generator = settings.benchmark.generator
    frame = with_outcomes(build_scenario(load_or_build_base(generator), generator, generator.product), 1)

    first = assign_splits(frame, settings, settings.split_seed)
    other = assign_splits(frame, settings, settings.split_seed + 1000)

    assert set(first) == set(SPLITS)
    by_customer = {name: set(frame.loc[first == name, "customer_ref"]) for name in SPLITS}
    assert all(by_customer[a].isdisjoint(by_customer[b]) for a in SPLITS for b in SPLITS if a < b)
    assert set(frame.loc[first == "test", "customer_ref"]) == set(frame.loc[other == "test", "customer_ref"])
    assert not np.array_equal(first, other)


def test_training_writes_a_labeled_artifact_per_learner_with_a_contract_evaluation(trained: dict[str, Any]) -> None:
    versions = {}
    for learner in TRAINED:
        result = trained["results"][learner]
        directory: Path = result["artifact"]
        manifest = json.loads((directory / MANIFEST_FILE).read_text(encoding="utf-8"))
        versions[learner] = result["version"]

        assert directory.name == result["version"]
        assert result["version"].startswith("crm_uplift-20261210-")
        assert manifest["schema_version"] == 2
        assert manifest["provenance"] == "semi_synthetic"
        assert manifest["learner"] == learner
        assert manifest["calibration"] == ("isotonic" if learner.endswith("_isotonic") else "none")
        if learner == UPLIFT_LEARNER_X:
            assert 0.0 < manifest["treated_share"] < 1.0  # the constant propensity of the X uplift
        if learner == UPLIFT_LEARNER_ENSEMBLE:
            assert manifest["members"] == ["s", "t", "x", "dr"]
            assert set(UPLIFT_LEARNER_FILES[learner]) <= set(manifest["files"])
        if learner == UPLIFT_LEARNER_S_ISOTONIC:
            calibration = directory / UPLIFT_CALIBRATION_FILE
            tables = json.loads(calibration.read_text(encoding="utf-8"))
            assert set(tables) == {"treated", "control"}
            assert manifest["files"][UPLIFT_CALIBRATION_FILE] == hashlib.sha256(calibration.read_bytes()).hexdigest()
        assert "not an effect estimate" in manifest["label"]
        assert manifest["feature_order"] == list(FEATURE_FIELDS)
        assert set(manifest["segment_rules"]) == {
            "do_not_disturb_uplift_below",
            "persuadable_uplift_at_least",
            "sure_thing_control_rate_at_least",
        }
        assert set(manifest["files"]) == {*UPLIFT_LEARNER_FILES[learner], EVALUATION_FILE}
        assert set(manifest["files"]) == {path.name for path in directory.iterdir()} - {MANIFEST_FILE}
        assert manifest["training_data"]["scenario"] == "product"

        evaluation = ModelEvaluation.model_validate_json((directory / EVALUATION_FILE).read_text(encoding="utf-8"))
        assert evaluation.model_version == result["version"]
        assert evaluation.learner == learner
        assert evaluation.scenario == "product" and evaluation.split == "test" and evaluation.data_kind == "semi_synthetic"
        assert [metric.key for metric in evaluation.metrics] == list(EVALUATION_METRIC_KEYS)
        assert all(metric.value is not None and metric.ci_low is not None for metric in evaluation.metrics)
        assert len(evaluation.deciles) == 10 and len(evaluation.curves.qini.points) == 101
        assert sum(decile.rows for decile in evaluation.deciles) == evaluation.rows

    assert versions[UPLIFT_LEARNER_S] != versions[UPLIFT_LEARNER_T]


def test_each_learner_booster_keeps_the_rounds_its_manifest_records(trained: dict[str, Any]) -> None:
    s_dir = trained["results"][UPLIFT_LEARNER_S]["artifact"]
    s_manifest = json.loads((s_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    assert xgb.Booster(model_file=str(s_dir / UPLIFT_MODEL_FILE)).num_boosted_rounds() == s_manifest["rounds"]["s"]

    t_dir = trained["results"][UPLIFT_LEARNER_T]["artifact"]
    t_manifest = json.loads((t_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    for file_name, key in ((UPLIFT_TREATED_FILE, "treated"), (UPLIFT_CONTROL_FILE, "control")):
        assert xgb.Booster(model_file=str(t_dir / file_name)).num_boosted_rounds() == t_manifest["rounds"][key]


def test_each_report_names_its_learner_and_states_known_effect_metrics_with_intervals(trained: dict[str, Any]) -> None:
    for learner in TRAINED:
        report = (trained["root"] / f"report_{learner}.md").read_text(encoding="utf-8")

        assert report.startswith(f"# CRM uplift demo ({learner}): pipeline validation")
        assert f"learner `{learner}`" in report
        assert "Share of the perfect gain in the top 20%" in report
        assert "Perfect score" in report and "Random mean" in report
        assert "customer-level Poisson bootstrap" in report
        assert "No accuracy is reported" in report
        assert "## Deciles" in report and "## Limits" in report


@pytest.mark.parametrize("learner", LEARNERS)
def test_the_service_serves_each_new_artifact_and_its_evaluation(trained: dict[str, Any], learner: str) -> None:
    settings = load_train_settings(trained["demo"], trained["root"])
    panel = load_or_build_base(settings.benchmark.generator).panel.drop_duplicates("contact_id").head(3)
    items = [
        {"subject_id": row["contact_id"], "features": {name: float(row[name]) for name in FEATURE_FIELDS}}
        for _, row in panel.iterrows()
    ]
    result = trained["results"][learner]
    service_settings = ServiceSettings(
        key=KEY, artifacts_dir=trained["root"] / "models", config=ServingConfig(max_batch_size=50)
    )

    with TestClient(create_app(service_settings), raise_server_exceptions=False) as client:
        response = client.post(
            "/score/uplift",
            json={"model_version": result["version"], "feature_schema_version": 1, "items": items},
            headers={"X-Parley-Ml-Key": KEY},
        )

    assert response.status_code == 200, response.text
    body = response.json()
    assert body["provenance"] == "semi_synthetic"
    assert body["model_version"] == result["version"]
    assert {score["segment"] for score in body["scores"]} <= {"persuadable", "sure_thing", "lost_cause", "do_not_disturb"}

    model = load_registry(trained["root"] / "models").find(result["version"])
    assert model is not None and model.available and model.learner == learner and model.evaluation is not None
    matrix = np.asarray([[float(item["features"][name]) for name in FEATURE_FIELDS] for item in items], dtype=np.float32)
    directory = result["artifact"]
    if learner == UPLIFT_LEARNER_S:
        saved = xgb.Booster(model_file=str(directory / UPLIFT_MODEL_FILE))
        flag = np.ones((len(items), 1), dtype=np.float32)
        expected_treated = saved.inplace_predict(np.hstack([flag, matrix]))
        expected_control = saved.inplace_predict(np.hstack([0 * flag, matrix]))
    else:
        expected_treated = xgb.Booster(model_file=str(directory / UPLIFT_TREATED_FILE)).inplace_predict(matrix)
        expected_control = xgb.Booster(model_file=str(directory / UPLIFT_CONTROL_FILE)).inplace_predict(matrix)
    for score, p_treated, p_control in zip(body["scores"], expected_treated, expected_control, strict=True):
        assert score["p_treated"] == pytest.approx(float(p_treated), abs=1e-6)
        assert score["p_control"] == pytest.approx(float(p_control), abs=1e-6)


def test_a_rerun_of_the_same_configs_gives_the_same_artifact_bytes_and_needs_reproduce(trained: dict[str, Any]) -> None:
    config_sha = load_train_settings(trained["demo"], trained["root"]).config_sha256
    for learner in TRAINED:
        with pytest.raises(AccessLogError, match="--reproduce"):
            check_access(trained["root"] / f"test_access_{learner}.json", config_sha, reproduce=False)
        with pytest.raises(AccessLogError, match="different configuration"):
            check_access(trained["root"] / f"test_access_{learner}.json", "0" * 64, reproduce=True)

    again = run(trained["demo"], root=trained["root"], reproduce=True)

    for learner in TRAINED:
        first = trained["results"][learner]
        names = (*UPLIFT_LEARNER_FILES[learner], EVALUATION_FILE, MANIFEST_FILE)
        before = {name: hashlib.sha256((first["artifact"] / name).read_bytes()).hexdigest() for name in names}
        assert again[learner]["version"] == first["version"]
        after = {name: hashlib.sha256((again[learner]["artifact"] / name).read_bytes()).hexdigest() for name in names}
        assert after == before


def test_training_refuses_a_stub_in_the_artifact_root(tmp_path: Path, tiny_setup: dict[str, Path]) -> None:
    import yaml  # noqa: PLC0415

    raw = yaml.safe_load(tiny_setup["demo"].read_text(encoding="utf-8"))
    raw["artifact"]["root"] = str(tmp_path / "models")
    config = tmp_path / "demo.yaml"
    config.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    write_stub_uplift(tmp_path / "models")

    with pytest.raises(ValueError, match="remove the stub before training"):
        run(config, root=tiny_setup["root"])


@pytest.mark.parametrize("learner", LEARNERS)
def test_the_committed_reports_state_the_served_default(learner: str) -> None:
    report = (ML_ROOT / "results" / f"crm_uplift_demo_{learner}.md").read_text(encoding="utf-8")

    assert SERVED_DEFAULT_NOTE in report
    assert report.startswith(f"# CRM uplift demo ({learner}): pipeline validation on semi-synthetic data")


def _selection_grids() -> dict[str, tuple[float, ...]]:
    return {
        "do_not_disturb_uplift_below": (-0.10, -0.05, -0.02),
        "persuadable_uplift_at_least": (0.05, 0.10),
        "sure_thing_control_rate_at_least": (0.30, 0.50),
    }


def test_do_not_disturb_is_switched_off_without_true_do_not_disturb_customers_or_below_the_floor() -> None:
    uplift = np.zeros(100)
    uplift[:20] = -0.5
    labels = np.array(["lost_cause"] * 100, dtype=object)

    rules, diagnostics = choose_segment_rules(uplift, np.full(100, 0.2), labels, _selection_grids(), 0.50)

    assert rules["do_not_disturb_uplift_below"] == DND_DISABLED_THRESHOLD
    assert diagnostics["do_not_disturb_enabled"] is False
    assert diagnostics["true_do_not_disturb_rows"] == 0

    labels[50:60] = "do_not_disturb"  # the predicted rows are not the true ones: precision 0 stays under the floor
    rules, diagnostics = choose_segment_rules(uplift, np.full(100, 0.2), labels, _selection_grids(), 0.50)
    assert rules["do_not_disturb_uplift_below"] == DND_DISABLED_THRESHOLD


def test_do_not_disturb_is_enabled_when_the_threshold_meets_the_floor() -> None:
    uplift = np.zeros(100)
    uplift[:20] = -0.5
    labels = np.array(["do_not_disturb"] * 20 + ["lost_cause"] * 80, dtype=object)

    rules, diagnostics = choose_segment_rules(uplift, np.full(100, 0.2), labels, _selection_grids(), 0.50)

    assert rules["do_not_disturb_uplift_below"] == pytest.approx(-0.10)
    assert diagnostics["do_not_disturb_precision"] == pytest.approx(1.0)
    assert diagnostics["do_not_disturb_rows"] == 20


def test_macro_f1_averages_over_the_four_served_labels() -> None:
    true = np.array(["persuadable", "do_not_disturb"] + ["lost_cause"] * 98, dtype=object)
    predicted = np.array(["persuadable", "lost_cause"] + ["lost_cause"] * 98, dtype=object)

    score = macro_f1(true, predicted, SEGMENT_LABELS)

    assert score == pytest.approx((1.0 + 0.0 + 0.0 + 2 * 98 / (2 * 98 + 1)) / 4)
