from dataclasses import replace
from pathlib import Path

import numpy as np
import pytest

from parley_ml.serving.artifacts import UPLIFT_LEARNER_S, UPLIFT_LEARNER_T
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.compare_crm_demo import (
    ComparisonError,
    ComparisonSettings,
    choose_learner,
    load_comparison_settings,
    margin_note,
    paired_difference,
    set_served_default,
    summarize_comparison,
)

CONFIDENCE = 0.95
PRIMARY = "policy_value_top"
T_VALUES = [0.020, 0.022, 0.018, 0.021, 0.019]


def _settings(tmp_path: Path, evaluation_split: str = "validation_selection") -> ComparisonSettings:
    return ComparisonSettings(
        demo_config=tmp_path / "demo.yaml",
        evaluation_split=evaluation_split,
        repeats=len(T_VALUES),
        repeat_stride=1000,
        primary_metric=PRIMARY,
        secondary_metrics=("pehe",),
        confidence=CONFIDENCE,
        margin=0.0,
        simplicity=(UPLIFT_LEARNER_S, UPLIFT_LEARNER_T),
        serving_config=tmp_path / "serving.yaml",
        served_model="crm_uplift",
        results_md=tmp_path / "comparison.md",
        results_json=tmp_path / "comparison.json",
        config_sha256="0" * 64,
        demo_config_sha256="1" * 64,
    )


def _seed_rows(values: dict[str, list[float]]) -> list[dict]:
    return [
        {
            "repeat": index,
            **{name: {"rounds": {}, "metrics": {PRIMARY: values[name][index], "pehe": 0.04}} for name in values},
        }
        for index in range(len(T_VALUES))
    ]


def test_the_higher_mean_wins_whatever_the_order_of_the_candidates() -> None:
    means = {UPLIFT_LEARNER_T: 0.91, UPLIFT_LEARNER_S: 0.87}

    assert choose_learner(means, (UPLIFT_LEARNER_T, UPLIFT_LEARNER_S)) == UPLIFT_LEARNER_T
    assert choose_learner(means, (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T)) == UPLIFT_LEARNER_T


def test_a_tie_goes_to_the_first_listed_learner_and_a_non_finite_mean_is_refused() -> None:
    tied = {UPLIFT_LEARNER_T: 0.5, UPLIFT_LEARNER_S: 0.5}

    assert choose_learner(tied, (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T)) == UPLIFT_LEARNER_S
    with pytest.raises(ComparisonError):
        choose_learner({UPLIFT_LEARNER_T: float("nan"), UPLIFT_LEARNER_S: 0.5}, (UPLIFT_LEARNER_T, UPLIFT_LEARNER_S))


def test_within_the_margin_the_simpler_learner_wins_and_an_uncalibrated_learner_beats_its_calibrated_twin() -> None:
    means = {UPLIFT_LEARNER_T: 0.910, UPLIFT_LEARNER_S: 0.905}
    order = (UPLIFT_LEARNER_T, UPLIFT_LEARNER_S)
    complexity = {UPLIFT_LEARNER_T: (1, 0), UPLIFT_LEARNER_S: (0, 0)}

    assert choose_learner(means, order, margin=0.0, complexity=complexity) == UPLIFT_LEARNER_T
    assert choose_learner(means, order, margin=0.01, complexity=complexity) == UPLIFT_LEARNER_S

    twins = {UPLIFT_LEARNER_S: 0.5, "s_learner_isotonic": 0.5}
    calibrated_order = (UPLIFT_LEARNER_S, "s_learner_isotonic")
    chosen = choose_learner(twins, calibrated_order, margin=0.0, complexity={UPLIFT_LEARNER_S: (0, 0), "s_learner_isotonic": (0, 1)})
    assert chosen == UPLIFT_LEARNER_S


def test_paired_difference_is_other_minus_chosen_with_a_t_interval() -> None:
    better = paired_difference([v + 0.02 + 0.005 * i for i, v in enumerate(T_VALUES)], T_VALUES, CONFIDENCE)
    worse = paired_difference([v - 0.10 + 0.005 * i for i, v in enumerate(T_VALUES)], T_VALUES, CONFIDENCE)

    assert better["ci_low"] < better["mean_difference"] < better["ci_high"]
    assert better["ci_low"] > 0.0
    assert better["repeats_other_at_least_chosen"] == len(T_VALUES)
    assert worse["ci_high"] < 0.0
    assert worse["repeats_other_at_least_chosen"] == 0


def test_the_summary_chooses_the_same_learner_for_either_candidate_order(tmp_path: Path) -> None:
    rows = _seed_rows({UPLIFT_LEARNER_S: [v - 0.005 for v in T_VALUES], UPLIFT_LEARNER_T: T_VALUES})

    forward = summarize_comparison(_settings(tmp_path), (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T), rows)
    backward = summarize_comparison(_settings(tmp_path), (UPLIFT_LEARNER_T, UPLIFT_LEARNER_S), rows)

    assert forward["decision"] == backward["decision"] == UPLIFT_LEARNER_T
    assert list(forward["differences_to_chosen"]) == [UPLIFT_LEARNER_S]
    assert forward["differences_to_chosen"][UPLIFT_LEARNER_S]["mean_difference"] == pytest.approx(-0.005)


def test_the_comparison_never_reads_the_test_split(tmp_path: Path) -> None:
    config = tmp_path / "comparison.yaml"
    config.write_text(
        "demo_config: configs/crm_uplift_demo.yaml\n"
        "evaluation_split: test\n"
        "repeats: 2\n"
        "repeat_stride: 1000\n"
        f"primary_metric: {PRIMARY}\n"
        "secondary_metrics: [pehe]\n"
        "decision: {confidence: 0.95, margin: 0.0, simplicity: [s_learner, t_learner]}\n"
        "serving: {config: serving.yaml, model: crm_uplift}\n"
        "output: {results_md: r.md, results_json: r.json}\n",
        encoding="utf-8",
    )

    with pytest.raises(ValueError, match="never reads the test split"):
        load_comparison_settings(config)


def test_the_primary_metric_must_be_higher_is_better(tmp_path: Path) -> None:
    config = tmp_path / "comparison.yaml"
    config.write_text(
        "demo_config: configs/crm_uplift_demo.yaml\n"
        "evaluation_split: validation_selection\n"
        "repeats: 2\n"
        "repeat_stride: 1000\n"
        "primary_metric: pehe\n"
        "secondary_metrics: [policy_value_top]\n"
        "decision: {confidence: 0.95, margin: 0.0, simplicity: [s_learner, t_learner]}\n"
        "serving: {config: serving.yaml, model: crm_uplift}\n"
        "output: {results_md: r.md, results_json: r.json}\n",
        encoding="utf-8",
    )

    with pytest.raises(ValueError, match="higher-is-better"):
        load_comparison_settings(config)


def test_the_decision_changes_only_the_default_learner_line_of_its_model(tmp_path: Path) -> None:
    serving = tmp_path / "serving.yaml"
    serving.write_text(
        "# comment kept\nmax_batch_size: 1000\ndefault_learners:\n  crm_uplift: s_learner\n  other_model: t_learner\n",
        encoding="utf-8",
    )

    set_served_default(serving, "crm_uplift", "t_learner_isotonic")

    assert serving.read_text(encoding="utf-8") == (
        "# comment kept\nmax_batch_size: 1000\ndefault_learners:\n  crm_uplift: t_learner_isotonic\n  other_model: t_learner\n"
    )
    with pytest.raises(ComparisonError, match="not a served learner"):
        set_served_default(serving, "crm_uplift", "crm_uplift_learner")
    with pytest.raises(ComparisonError, match="exactly one"):
        set_served_default(serving, "missing_model", "s_learner")


def test_the_real_comparison_config_is_valid_and_decides_on_policy_value() -> None:
    settings = load_comparison_settings(ML_ROOT / "configs" / "crm_uplift_learner_comparison.yaml")

    assert settings.primary_metric == "policy_value_top"
    assert settings.evaluation_split == "validation_selection"
    assert settings.repeats >= 10


def test_when_every_learner_is_within_the_margin_the_note_says_which_learner_beats_the_others(tmp_path: Path) -> None:
    settings = replace(_settings(tmp_path), margin=0.01)
    rows = _seed_rows({UPLIFT_LEARNER_S: T_VALUES, UPLIFT_LEARNER_T: [value + 0.0005 for value in T_VALUES]})
    summary = summarize_comparison(settings, (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T), rows)

    note = margin_note(settings, rows, summary)

    assert note is not None
    assert note.startswith(f"margin not decisive: {UPLIFT_LEARNER_T} has the highest mean")
    assert "beats every other learner on the paired interval" in note
    wide = replace(settings, margin=0.0)
    assert margin_note(wide, rows, summary) is None
