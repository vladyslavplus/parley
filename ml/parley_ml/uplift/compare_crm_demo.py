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
import json
import re
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Final

import numpy as np
import yaml
from scipy.stats import t as student_t

from parley_ml.datasets.checksums import write_json
from parley_ml.evaluation.uplift_suite import METRIC_DIRECTION, METRIC_KEYS, PreparedScores
from parley_ml.serving.artifacts import UPLIFT_LEARNERS
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_generator import build_scenario, load_or_build_base, with_outcomes
from parley_ml.uplift.crm_protocol import fit_learner, learner_scores, predict_arms, scored_rows
from parley_ml.uplift.benchmark import require_tuned
from parley_ml.uplift.learners import LearnerSpec, bind_tuned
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
    serving_config: Path  # the decision is written to default_learners of this file
    served_model: str
    evaluation_split: str
    repeats: int
    repeat_stride: int
    primary_metric: str
    secondary_metrics: tuple[str, ...]
    confidence: float
    margin: float  # pre-declared: learners whose mean is within this of the best are equally good
    simplicity: tuple[str, ...]  # served learner names, simplest first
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
    serving = raw["serving"]
    settings = ComparisonSettings(
        demo_config=demo_config,
        evaluation_split=str(raw["evaluation_split"]),
        repeats=int(raw["repeats"]),
        repeat_stride=int(raw["repeat_stride"]),
        primary_metric=str(raw["primary_metric"]),
        secondary_metrics=tuple(str(name) for name in raw["secondary_metrics"]),
        confidence=float(decision["confidence"]),
        margin=float(decision["margin"]),
        simplicity=tuple(str(name) for name in decision["simplicity"]),
        serving_config=root / str(serving["config"]),
        served_model=str(serving["model"]),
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
    if settings.margin < 0.0 or not np.isfinite(settings.margin):
        raise ValueError("decision.margin must be a finite non-negative number")
    if len(set(settings.simplicity)) != len(settings.simplicity) or any(
        name not in UPLIFT_LEARNERS for name in settings.simplicity
    ):
        raise ValueError(f"decision.simplicity must list distinct served learners from {list(UPLIFT_LEARNERS)}")
    return settings


def complexity_key(spec: LearnerSpec, simplicity: Sequence[str]) -> tuple[int, int]:
    """Rank of a learner in the declared simplicity order, then uncalibrated before calibrated."""
    if spec.learner not in simplicity:
        raise ComparisonError(f"learner {spec.id} has no place in decision.simplicity")
    return simplicity.index(spec.learner), int(spec.calibrated)


def choose_learner(
    means: Mapping[str, float],
    order: Sequence[str],
    margin: float = 0.0,
    complexity: Mapping[str, tuple[int, int]] | None = None,
) -> str:
    """The learner with the highest mean. Learners within ``margin`` of that best are equally good; among them the simplest
    by ``complexity`` wins. Without ``complexity`` a tie keeps the learner listed first in ``order``."""
    if not all(np.isfinite(means[name]) for name in order):
        raise ComparisonError(f"primary means must be finite to decide: {dict(means)}")
    best = max(means[name] for name in order)
    within = [name for name in order if best - means[name] <= margin]
    if complexity is None:
        return next(name for name in order if means[name] == best)
    return min(within, key=lambda name: (complexity[name], order.index(name)))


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


def evaluate_repeats(settings: ComparisonSettings, train: TrainSettings, specs: Sequence[LearnerSpec]) -> list[dict[str, Any]]:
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
        for spec in specs:
            learner, rounds = fit_learner(
                spec, frame.loc[splits == SPLIT_TRAIN], frame.loc[splits == SPLIT_VALIDATION_MODEL], boosters
            )
            uplift = learner_scores(learner, scored)
            p_treated, p_control = predict_arms(learner, scored)
            prepared = PreparedScores(
                scored_rows(scored, uplift, p_treated, p_control, propensity, generator.labels.persuadable_tau_at_least),
                train.benchmark.top_share,
                train.benchmark.grid_points,
            )
            point = prepared.metrics()
            entry[spec.id] = {"rounds": rounds, "metrics": {key: point[key] for key in settings.metrics}}
        rows.append(entry)
        primary_name = settings.primary_metric
        values = " ".join(f"{spec.id}={entry[spec.id]['metrics'][primary_name]:.5f}" for spec in specs)
        print(f"{LOG_PREFIX} repeat {index} {primary_name} {values}", flush=True)
    return rows


def summarize_comparison(
    settings: ComparisonSettings,
    order: Sequence[str],
    repeat_rows: list[dict[str, Any]],
    complexity: Mapping[str, tuple[int, int]] | None = None,
) -> dict[str, Any]:
    primary = settings.primary_metric
    means = {name: float(np.mean([row[name]["metrics"][primary] for row in repeat_rows])) for name in order}
    chosen = choose_learner(means, order, settings.margin, complexity)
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
        f"the learner with the highest mean `{settings.primary_metric}` over the repeats is the best. Learners whose mean "
        f"is within {settings.margin:g} of the best are equally good, and the simplest of them is chosen; the simplicity "
        f"order is {' < '.join(settings.simplicity)}, an uncalibrated learner before its calibrated version (a tie with no "
        "simplicity order goes to the learner listed first in the demo config). Every other learner is reported as a paired "
        f"difference to the chosen one (other minus chosen) with a {settings.confidence:.0%} two-sided t interval."
    )


def margin_note(settings: ComparisonSettings, repeat_rows: list[dict[str, Any]], summary: dict[str, Any]) -> str | None:
    """When every learner is within the margin of the best mean, the margin decides nothing: say which learner is best and
    which paired intervals separate it from the others. Returns None when the margin does not cover all learners."""
    order: list[str] = summary["order"]
    means: dict[str, float] = summary["primary_means"]
    best = max(order, key=lambda name: means[name])
    if not all(means[best] - means[name] <= settings.margin for name in order):
        return None
    primary = settings.primary_metric
    beaten, not_separated = [], []
    for name in order:
        if name == best:
            continue
        # Higher is better: the best learner beats ``name`` when ``name`` minus the best has an interval entirely below 0.
        item = paired_difference(
            [row[name]["metrics"][primary] for row in repeat_rows],
            [row[best]["metrics"][primary] for row in repeat_rows],
            settings.confidence,
        )
        (beaten if item["ci_high"] < 0.0 else not_separated).append(name)
    if not not_separated:
        return (
            f"margin not decisive: {best} has the highest mean and beats every other learner on the paired interval."
        )
    beats = ", ".join(beaten) if beaten else "no other learner"
    return (
        f"margin not decisive: {best} has the highest mean; on the paired interval it beats {beats}, and it does not "
        f"separate from {', '.join(not_separated)}."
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
        f"- Decision: **{chosen}**. Written to `default_learners.{settings.served_model}` in `{settings.serving_config.name}`.",
    ]
    note = margin_note(settings, repeat_rows, summary)
    if note is not None:
        lines.append(f"- {note}")
    lines.append("")
    return "\n".join(lines)


def run(config_path: Path, root: Path = ML_ROOT) -> dict[str, Any]:
    settings = load_comparison_settings(config_path, root)
    train = load_train_settings(settings.demo_config, root)
    require_tuned(train.benchmark)
    specs = [bind_tuned(spec, train.benchmark.tuned_params) for spec in train.specs]
    order = [spec.id for spec in specs]
    complexity = {spec.id: complexity_key(spec, settings.simplicity) for spec in specs}
    repeat_rows = evaluate_repeats(settings, train, specs)
    summary = summarize_comparison(settings, order, repeat_rows, complexity)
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
    set_served_default(settings.serving_config, settings.served_model, summary["decision"])
    return result


def set_served_default(path: Path, model: str, learner: str) -> None:
    """Write the chosen learner into the single ``default_learners`` line of the model in the serving config.

    Only that line changes; the rest of the file (comments included) is kept byte for byte.
    """
    if learner not in UPLIFT_LEARNERS:
        raise ComparisonError(f"the decision {learner!r} is not a served learner")
    text = path.read_text(encoding="utf-8")
    pattern = re.compile(rf"^(  {re.escape(model)}: )[^\r\n]*$", re.MULTILINE)
    updated, count = pattern.subn(lambda match: f"{match.group(1)}{learner}", text)
    if count != 1:
        raise ComparisonError(f"{path} must hold exactly one default_learners entry for {model!r}, found {count}")
    if updated != text:
        path.write_text(updated, encoding="utf-8", newline="\n")


def render_stored(config_path: Path, root: Path = ML_ROOT) -> Path:
    """Re-render the md from the stored result file. Fits nothing and leaves the serving config alone."""
    settings = load_comparison_settings(config_path, root)
    stored = json.loads(settings.results_json.read_text(encoding="utf-8"))
    summary = {key: stored[key] for key in ("order", "decision", "primary_means", "differences_to_chosen", "learners")}
    settings.results_md.write_text(render_report(settings, stored["repeats"], summary), encoding="utf-8", newline="\n")
    return settings.results_md


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Compare the uplift learners of the crm_uplift demo on validation rows.")
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG, help="Path to the comparison config")
    parser.add_argument(
        "--render-stored", action="store_true", help="Only re-render the md from the stored result file (no fit, no serving write)"
    )
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    if args.render_stored:
        print(f"{LOG_PREFIX} rendered {render_stored(config)}", flush=True)
        return
    result = run(config)
    print(f"{LOG_PREFIX} done decision={result['decision']}", flush=True)


if __name__ == "__main__":
    main()
