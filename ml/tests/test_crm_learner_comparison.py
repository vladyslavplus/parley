from pathlib import Path

import numpy as np
import pytest

from parley_ml.serving.artifacts import UPLIFT_LEARNER_S, UPLIFT_LEARNER_T
from parley_ml.uplift.compare_crm_demo import (
    ComparisonError,
    ComparisonSettings,
    choose_learner,
    load_comparison_settings,
    paired_difference,
    summarize_comparison,
)

CONFIDENCE = 0.95
PRIMARY = "share_of_perfect_gain"
T_VALUES = [0.50, 0.52, 0.48, 0.51, 0.49]


def _settings(tmp_path: Path, evaluation_split: str = "validation_selection") -> ComparisonSettings:
    return ComparisonSettings(
        demo_config=tmp_path / "demo.yaml",
        evaluation_split=evaluation_split,
        primary_metric=PRIMARY,
        secondary_metrics=("auc_persuadable",),
        confidence=CONFIDENCE,
        results_md=tmp_path / "comparison.md",
        results_json=tmp_path / "comparison.json",
        config_sha256="0" * 64,
        demo_config_sha256="1" * 64,
    )


def _seed_rows(values: dict[str, list[float]]) -> list[dict]:
    return [
        {
            "seed": index,
            **{name: {"rounds": {}, "metrics": {PRIMARY: values[name][index], "auc_persuadable": 0.9}} for name in values},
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


def test_paired_difference_is_other_minus_chosen_with_a_t_interval() -> None:
    better = paired_difference([v + 0.02 + 0.005 * i for i, v in enumerate(T_VALUES)], T_VALUES, CONFIDENCE)
    worse = paired_difference([v - 0.10 + 0.005 * i for i, v in enumerate(T_VALUES)], T_VALUES, CONFIDENCE)

    assert better["ci_low"] < better["mean_difference"] < better["ci_high"]
    assert better["ci_low"] > 0.0
    assert better["seeds_other_at_least_chosen"] == len(T_VALUES)
    assert worse["ci_high"] < 0.0
    assert worse["seeds_other_at_least_chosen"] == 0


def test_the_summary_chooses_the_same_learner_for_either_candidate_order(tmp_path: Path) -> None:
    rows = _seed_rows({UPLIFT_LEARNER_S: [v - 0.05 for v in T_VALUES], UPLIFT_LEARNER_T: T_VALUES})

    forward = summarize_comparison(_settings(tmp_path), (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T), rows)
    backward = summarize_comparison(_settings(tmp_path), (UPLIFT_LEARNER_T, UPLIFT_LEARNER_S), rows)

    assert forward["decision"] == backward["decision"] == UPLIFT_LEARNER_T
    assert list(forward["differences_to_chosen"]) == [UPLIFT_LEARNER_S]
    assert forward["differences_to_chosen"][UPLIFT_LEARNER_S]["mean_difference"] == pytest.approx(-0.05)


def test_the_comparison_never_reads_the_test_split(tmp_path: Path) -> None:
    config = tmp_path / "comparison.yaml"
    config.write_text(
        "demo_config: configs/crm_uplift_demo.yaml\n"
        "evaluation_split: test\n"
        f"primary_metric: {PRIMARY}\n"
        "secondary_metrics: [auc_persuadable]\n"
        "decision: {confidence: 0.95}\n"
        "output: {results_md: r.md, results_json: r.json}\n",
        encoding="utf-8",
    )

    with pytest.raises(ValueError, match="never reads the test split"):
        load_comparison_settings(config)
