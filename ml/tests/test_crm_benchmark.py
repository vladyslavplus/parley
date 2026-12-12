"""crm_uplift benchmark: pre-registered config, one tiny scenario end to end (process pool, resume, access log, report) and
the paired, Holm-adjusted comparison table."""

from __future__ import annotations

import copy
from dataclasses import replace
import json
from pathlib import Path
from typing import Any

import pytest
import yaml

from parley_ml.evaluation.uplift_suite import METRIC_KEYS
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.benchmark import evaluate_cell, load_benchmark_settings, load_cell_result, run
from parley_ml.uplift.benchmark_report import _incomplete_attempt_notes, paired, primary_comparisons, render_report
from parley_ml.uplift.crm_generator import Cell, load_or_build_base
from parley_ml.uplift.test_access import AccessLogError, hash_files

CELL = Cell("linear", 0.03, "high", 0.50, "all")


def test_the_real_benchmark_config_pre_registers_the_primary_comparisons() -> None:
    settings = load_benchmark_settings(ML_ROOT / "configs" / "crm_uplift_benchmark.yaml")

    assert settings.learners == ("s_learner", "t_learner")
    assert settings.baseline_learner == "t_learner" and settings.candidates == ("s_learner",)
    assert settings.primary_metrics == ("pehe", "policy_value_top")
    assert settings.repeats >= 20 and settings.booster_params["subsample"] < 1 and settings.booster_params["colsample_bytree"] < 1
    assert settings.config_sha256 == hash_files(settings.config_path, settings.generator_path)


def test_a_tiny_scenario_runs_through_the_pool_resumes_and_is_guarded_by_the_access_log(tiny_setup: dict[str, Path]) -> None:
    root, config = tiny_setup["root"], tiny_setup["benchmark"]
    settings = load_benchmark_settings(config, root)

    outcome = run(config, root=root, only=[CELL.cell_id])

    assert outcome["cells"] == 1
    result = load_cell_result(settings, CELL)
    assert result is not None and result["cell"]["family"] == "linear" and result["repeats"] == settings.repeats
    for learner in settings.learners:
        metrics = result["learners"][learner]["metrics"]
        assert set(metrics) == set(METRIC_KEYS)
        assert all(len(item["draws"]) == settings.bootstrap_replicates for item in metrics.values())
        assert metrics["pehe"]["ci_low"] <= metrics["pehe"]["mean"] <= metrics["pehe"]["ci_high"]
    assert result["effect"]["achieved"]["ate"] == pytest.approx(CELL.ate, abs=settings.generator.ate_tolerance)
    report = settings.results_md.read_text(encoding="utf-8")
    assert "Primary comparisons" in report and "Holm" in report and "Baseline model p0" in report
    assert settings.results_csv.read_text(encoding="utf-8").count("\n") == 3  # header and one row per learner

    log = json.loads(settings.test_access.read_text(encoding="utf-8"))
    assert log["attempts"][0]["config_sha256"] == settings.config_sha256 and log["attempts"][0]["outcome"] == "completed"
    with pytest.raises(AccessLogError, match="--reproduce"):
        run(config, root=root, only=[CELL.cell_id])
    again = run(config, root=root, reproduce=True, only=[CELL.cell_id])  # resumes from the stored result
    assert again["cells"] == 1
    assert json.loads(settings.test_access.read_text(encoding="utf-8"))["openings"] == 2

    changed = yaml.safe_load(config.read_text(encoding="utf-8"))
    changed["protocol"]["repeats"] = 3
    altered = root / "benchmark_altered.yaml"
    altered.write_text(yaml.safe_dump(changed, sort_keys=False), encoding="utf-8")
    with pytest.raises(AccessLogError, match="different configuration"):
        run(altered, root=root, reproduce=True, only=[CELL.cell_id])


def _fake(family: str, shift: float, tiny_setup: dict[str, Path]) -> dict[str, Any]:
    """One stored result with learner draws that differ by a constant shift between the two learners."""
    settings = load_benchmark_settings(tiny_setup["benchmark"], tiny_setup["root"])
    base = load_or_build_base(settings.generator)
    result = copy.deepcopy(evaluate_cell(settings, base, CELL))
    result["cell"]["family"] = family
    for key in ("pehe", "policy_value_top"):
        for learner, offset, stride in (("s_learner", shift, 7), ("t_learner", 0.0, 3)):
            item = result["learners"][learner]["metrics"][key]
            count = len(item["draws"])  # coprime strides: the same multiset of noise values in a different order
            item["draws"] = [0.03 + offset + 0.0002 * ((index * stride) % count) for index in range(count)]
            item["mean"] = float(sum(item["draws"]) / len(item["draws"]))
    return result


def test_primary_comparisons_are_paired_and_holm_adjusted(tiny_setup: dict[str, Path]) -> None:
    settings = load_benchmark_settings(tiny_setup["benchmark"], tiny_setup["root"])
    results = [_fake("linear", 0.01, tiny_setup), _fake("sparse", 0.0, tiny_setup)]

    difference = paired([results[0]], "s_learner", "t_learner", "policy_value_top")
    assert difference["mean"] == pytest.approx(0.01)
    assert difference["ci_low"] > 0 and difference["candidate_better_cells"] == 1

    rows = primary_comparisons(settings, results)
    assert len(rows) == 2 * 1 * 2  # families x candidates x primary metrics
    assert all(row["p_holm"] >= row["p_value"] for row in rows)
    shifted = {row["metric"]: row for row in rows if row["family"] == "linear"}
    assert shifted["policy_value_top"]["significant"] is True
    assert all(not row["significant"] for row in rows if row["family"] == "sparse")
    text = render_report(settings, load_or_build_base(settings.generator).metadata, results, 1.0)
    assert "s_learner better" in text and "no difference shown" in text


def test_the_disclosure_is_built_from_the_reason_of_each_incomplete_attempt(tmp_path: Path, tiny_setup: dict[str, Path]) -> None:
    settings = load_benchmark_settings(tiny_setup["benchmark"], tiny_setup["root"])
    log = tmp_path / "access.json"
    incomplete = {"attempt": 1, "config_sha256": settings.config_sha256, "opened_test_split": True, "reason": "stopped: a bug."}
    completed = {"attempt": 2, "config_sha256": settings.config_sha256, "opened_test_split": True, "outcome": "completed"}

    log.write_text(json.dumps({"schema_version": 1, "attempts": [incomplete, completed]}), encoding="utf-8")
    assert _incomplete_attempt_notes(replace(settings, test_access=log)) == [
        "Attempt 1 did not complete: stopped: a bug. The access log lists every attempt."
    ]

    log.write_text(json.dumps({"schema_version": 1, "attempts": [completed]}), encoding="utf-8")
    assert _incomplete_attempt_notes(replace(settings, test_access=log)) == []
