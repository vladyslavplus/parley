"""Compare the learners of the semi-synthetic ``crm_uplift`` demo on validation rows only.

Every learner in ``model.learners`` of the demo config is fit on identical inputs (product scenario rows, train customers,
early stopping on ``validation_model``, the booster settings of the benchmark) under every repeat. A repeat re-splits the
development customers (never the fixed test customers), draws a new simulated outcome and new booster seeds; repeat 0 is the
split of the served model. Rows of the configured evaluation split score the learners with the known-effect metrics. The
test split is never read here.

The rule is symmetric: the learner with the highest mean primary metric over the repeats is chosen. Every other learner is
reported as a paired difference to the chosen one (other minus chosen) with a two-sided t interval and the number of
repeats where it is at least the chosen one (for a lower-is-better metric the sign convention is the raw difference). Ties go
to the learner listed first in ``model.learners``. Secondary metrics are descriptive. This module does not write
``configs/serving.yaml``; the chosen learner is set there by hand.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.compare_crm_demo --config configs/crm_uplift_learner_comparison.yaml
"""

from __future__ import annotations

import argparse
import hashlib
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Final

import numpy as np
import yaml
from scipy.stats import t as student_t

from parley_ml.datasets.checksums import write_json
from parley_ml.evaluation.uplift_suite import METRIC_DIRECTION, METRIC_KEYS, PreparedScores
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_generator import build_scenario, load_or_build_base, with_outcomes
from parley_ml.uplift.crm_protocol import fit_learner, predict_arms, scored_rows
from parley_ml.uplift.train_crm_demo import (
    SPLIT_TEST,
    SPLIT_TRAIN,
    SPLIT_VALIDATION_MODEL,
    TrainSettings,
    assign_splits,
    load_train_settings,
    product_booster,
)

DEFAULT_CONFIG: Final = Path("configs/crm_uplift_learner_comparison.yaml")
LOG_PREFIX: Final = "[learner comparison]"
OUTCOME: Final = "conversion"
MIN_REPEATS_FOR_INTERVAL: Final = 2
NOTE: Final = (
    "Rows are `validation_selection` of the product scenario of the semi-synthetic generator (real covariates, simulated "
    "treated outcomes). The numbers compare the learners on a known simulated effect; they are not an effect estimate."
)


class ComparisonError(ValueError):
    """The comparison cannot produce a decision from the given repeat rows."""


@dataclass(frozen=True)
class ComparisonSettings:
    demo_config: Path
    evaluation_split: str
    repeats: int
    repeat_stride: int
    primary_metric: str
    secondary_metrics: tuple[str, ...]
    confidence: float
    results_md: Path
    results_json: Path
    config_sha256: str
    demo_config_sha256: str

    @property
    def metrics(self) -> tuple[str, ...]:
        return (self.primary_metric, *self.secondary_metrics)


def load_comparison_settings(config_path: Path, root: Path = ML_ROOT) -> ComparisonSettings:
    raw_bytes = config_path.read_bytes()
    raw = yaml.safe_load(raw_bytes.decode("utf-8"))
    demo_config = root / str(raw["demo_config"])
    decision = raw["decision"]
    output = raw["output"]
    settings = ComparisonSettings(
        demo_config=demo_config,
        evaluation_split=str(raw["evaluation_split"]),
        repeats=int(raw["repeats"]),
        repeat_stride=int(raw["repeat_stride"]),
        primary_metric=str(raw["primary_metric"]),
        secondary_metrics=tuple(str(name) for name in raw["secondary_metrics"]),
        confidence=float(decision["confidence"]),
        results_md=root / str(output["results_md"]),
        results_json=root / str(output["results_json"]),
        config_sha256=hashlib.sha256(raw_bytes).hexdigest(),
        demo_config_sha256=hashlib.sha256(demo_config.read_bytes()).hexdigest(),
    )
    if settings.evaluation_split == SPLIT_TEST:
        raise ValueError("the learner comparison never reads the test split")
    if any(name not in METRIC_KEYS for name in settings.metrics):
        raise ValueError(f"comparison metrics must come from {list(METRIC_KEYS)}")
    if METRIC_DIRECTION[settings.primary_metric] != 1:
        raise ValueError("the primary metric must be a higher-is-better metric: the highest mean wins")
    return settings


def choose_learner(means: Mapping[str, float], order: Sequence[str]) -> str:
    """The learner with the highest mean. A tie keeps the learner listed first in ``order``."""
    if not all(np.isfinite(means[name]) for name in order):
        raise ComparisonError(f"primary means must be finite to decide: {dict(means)}")
    chosen = order[0]
    for name in order[1:]:
        if means[name] > means[chosen]:
            chosen = name
    return chosen


def paired_difference(
    other_values: list[float] | np.ndarray,
    chosen_values: list[float] | np.ndarray,
    confidence: float,
) -> dict[str, Any]:
    """Paired ``other minus chosen`` per repeat with a two-sided t interval of the mean."""
    other = np.asarray(other_values, dtype=float)
    chosen = np.asarray(chosen_values, dtype=float)
    if other.shape != chosen.shape or other.ndim != 1:
        raise ComparisonError("per-repeat values of both learners must be equal-length vectors")
    if other.size < MIN_REPEATS_FOR_INTERVAL:
        raise ComparisonError(f"at least {MIN_REPEATS_FOR_INTERVAL} repeats are needed for an interval")
    difference = other - chosen
    mean = float(np.mean(difference))
    half_width = float(
        student_t.ppf(0.5 + confidence / 2.0, df=difference.size - 1) * np.std(difference, ddof=1) / np.sqrt(difference.size)
    )
    return {
        "other_values": other.tolist(),
        "chosen_values": chosen.tolist(),
        "differences": difference.tolist(),
        "mean_difference": mean,
        "ci_low": mean - half_width,
        "ci_high": mean + half_width,
        "confidence": confidence,
        "repeats_other_at_least_chosen": int(np.sum(other >= chosen)),
    }


def _stat(values: list[float]) -> dict[str, float]:
    array = np.asarray(values, dtype=float)
    return {"mean": float(np.mean(array)), "min": float(np.min(array)), "max": float(np.max(array))}


def evaluate_repeats(settings: ComparisonSettings, train: TrainSettings) -> list[dict[str, Any]]:
    generator = train.benchmark.generator
    base = load_or_build_base(generator)
    scenario = build_scenario(base, generator, generator.product)
    propensity = 1.0 - generator.product.control_share
    rows: list[dict[str, Any]] = []
    for index in range(settings.repeats):
        shift = index * settings.repeat_stride
        frame = with_outcomes(scenario, train.outcome_seed + shift)
        splits = assign_splits(frame, train, train.split_seed + shift)
        scored = frame.loc[splits == settings.evaluation_split]
        boosters = product_booster(train, train.model_seed + shift)
        entry: dict[str, Any] = {"repeat": index}
        for name in train.learners:
            learner, rounds = fit_learner(
                name, frame.loc[splits == SPLIT_TRAIN], frame.loc[splits == SPLIT_VALIDATION_MODEL], boosters
            )
            p_treated, p_control = predict_arms(learner, scored)
            prepared = PreparedScores(
                scored_rows(scored, p_treated, p_control, propensity, generator.labels.persuadable_tau_at_least),
                train.benchmark.top_share,
                train.benchmark.grid_points,
            )
            point = prepared.metrics()
            entry[name] = {"rounds": rounds, "metrics": {key: point[key] for key in settings.metrics}}
        rows.append(entry)
        primary_name = settings.primary_metric
        values = " ".join(f"{name}={entry[name]['metrics'][primary_name]:.5f}" for name in train.learners)
        print(f"{LOG_PREFIX} repeat {index} {primary_name} {values}", flush=True)
    return rows


def summarize_comparison(
    settings: ComparisonSettings, order: Sequence[str], repeat_rows: list[dict[str, Any]]
) -> dict[str, Any]:
    primary = settings.primary_metric
    means = {name: float(np.mean([row[name]["metrics"][primary] for row in repeat_rows])) for name in order}
    chosen = choose_learner(means, order)
    differences = {
        name: paired_difference(
            [row[name]["metrics"][primary] for row in repeat_rows],
            [row[chosen]["metrics"][primary] for row in repeat_rows],
            settings.confidence,
        )
        for name in order
        if name != chosen
    }
    learners = {
        name: {
            "rounds_per_repeat": [row[name]["rounds"] for row in repeat_rows],
            "metrics": {
                metric: _stat([row[name]["metrics"][metric] for row in repeat_rows]) for metric in settings.metrics
            },
        }
        for name in order
    }
    return {
        "order": list(order),
        "decision": chosen,
        "primary_means": means,
        "differences_to_chosen": differences,
        "learners": learners,
    }


def _rule_text(settings: ComparisonSettings) -> str:
    return (
        f"the learner with the highest mean `{settings.primary_metric}` over the repeats is chosen (ties go to the "
        f"learner listed first in the demo config). Every other learner is reported as a paired difference to the chosen "
        f"one (other minus chosen) with a {settings.confidence:.0%} two-sided t interval."
    )


def render_report(settings: ComparisonSettings, repeat_rows: list[dict[str, Any]], summary: dict[str, Any]) -> str:
    order: list[str] = summary["order"]
    chosen: str = summary["decision"]
    header_learners = " | ".join(order)
    lines = [
        "# Learner comparison on the crm_uplift product scenario",
        "",
        f"> {NOTE}",
        "",
        f"- Evaluation split: `{settings.evaluation_split}`. Repeats: {len(repeat_rows)} (repeat 0 is the split of the served model; each repeat re-splits the development customers and draws a new simulated outcome).",
        f"- Learners: {', '.join(f'`{name}`' for name in order)}, from `model.learners` of the demo config.",
        f"- Primary metric: `{settings.primary_metric}`. Secondary metrics are reported and do not decide.",
        "",
        f"## Per-repeat `{settings.primary_metric}`",
        "",
        f"| Repeat | {header_learners} |",
        "|---|" + "---|" * len(order),
    ]
    for row in repeat_rows:
        values = " | ".join(f"{row[name]['metrics'][settings.primary_metric]:.4f}" for name in order)
        lines.append(f"| {row['repeat']} | {values} |")
    lines += [
        "",
        "## Summary over repeats",
        "",
        f"| Metric | " + " | ".join(f"{name} mean" for name in order) + " |",
        "|---|" + "---|" * len(order),
    ]
    for metric in settings.metrics:
        means = " | ".join(f"{summary['learners'][name]['metrics'][metric]['mean']:.4f}" for name in order)
        lines.append(f"| {metric} | {means} |")
    lines += [
        "",
        f"## Paired differences to the chosen learner (`{settings.primary_metric}`)",
        "",
        f"| Other learner minus `{chosen}` | Mean difference | {settings.confidence:.0%} interval | Repeats other >= chosen |",
        "|---|---|---|---|",
    ]
    for name, item in summary["differences_to_chosen"].items():
        lines.append(
            f"| {name} | {item['mean_difference']:+.4f} | [{item['ci_low']:+.4f}, {item['ci_high']:+.4f}] | "
            f"{item['repeats_other_at_least_chosen']}/{len(repeat_rows)} |"
        )
    lines += [
        "",
        "## Decision",
        "",
        f"- Rule: {_rule_text(settings)}",
        f"- Mean `{settings.primary_metric}`: "
        + ", ".join(f"{name} {summary['primary_means'][name]:.4f}" for name in order)
        + ".",
        f"- Decision: **{chosen}**. Set `default_learners.crm_uplift` in `configs/serving.yaml` to match.",
        "",
        f"- {NOTE}",
        "",
    ]
    return "\n".join(lines)


def run(config_path: Path, root: Path = ML_ROOT) -> dict[str, Any]:
    settings = load_comparison_settings(config_path, root)
    train = load_train_settings(settings.demo_config, root)
    repeat_rows = evaluate_repeats(settings, train)
    summary = summarize_comparison(settings, train.learners, repeat_rows)
    result = {
        "evaluation_split": settings.evaluation_split,
        "primary_metric": settings.primary_metric,
        "secondary_metrics": list(settings.secondary_metrics),
        "confidence": settings.confidence,
        "config_sha256": settings.config_sha256,
        "demo_config_sha256": settings.demo_config_sha256,
        "repeats": repeat_rows,
        **summary,
    }
    write_json(settings.results_json, result)
    settings.results_md.parent.mkdir(parents=True, exist_ok=True)
    settings.results_md.write_text(render_report(settings, repeat_rows, summary), encoding="utf-8", newline="\n")
    return result


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Compare the uplift learners of the crm_uplift demo on validation rows.")
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG, help="Path to the comparison config")
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    result = run(config)
    print(f"{LOG_PREFIX} done decision={result['decision']}", flush=True)


if __name__ == "__main__":
    main()
