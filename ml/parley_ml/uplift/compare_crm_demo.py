"""Compare the S-learner against the T-learner on the semi-synthetic ``crm_uplift`` fixture, validation rows only.

Both learners are fit on identical inputs (stacked panel train rows, early stopping on ``validation_model``, the booster
settings of the demo config) under every seed of the demo seed table. Rows of the configured evaluation split score
them; the test split is never selected. The decision rule is read from the comparison config.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.compare_crm_demo --config configs/crm_uplift_learner_comparison.yaml
"""

from __future__ import annotations

import argparse
import hashlib
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Final

import numpy as np
import yaml
from scipy.stats import t as student_t

from parley_ml.datasets.checksums import write_json
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_demo_fixture import (
    SPLIT_TEST,
    SPLIT_TRAIN,
    SPLIT_VALIDATION_MODEL,
    build_fixture,
    feature_matrix,
    load_customer_refs,
    load_demo_orders,
    seeded_fixture,
    stack_training_rows,
)
from parley_ml.uplift.learners import BoosterSettings, SLearner, TLearner
from parley_ml.uplift.train_crm_demo import TrainSettings, load_train_settings, point_metrics, split_arrays

DEFAULT_CONFIG: Final = Path("configs/crm_uplift_learner_comparison.yaml")
LOG_PREFIX: Final = "[learner comparison]"
OUTCOME: Final = "conversion"
DECISION_S: Final = "s_learner"
DECISION_T: Final = "t_learner"
LEARNER_NAMES: Final[tuple[str, ...]] = ("s_learner", "t_learner")
MIN_SEEDS_FOR_INTERVAL: Final = 2
NOTE: Final = (
    "Rows are `validation_selection` of a semi-synthetic fixture (real covariates, simulated treated outcomes). "
    "The numbers compare two learners on a known injected effect; they are not an effect estimate."
)


@dataclass(frozen=True)
class ComparisonSettings:
    demo_config: Path
    evaluation_split: str
    primary_metric: str
    secondary_metrics: tuple[str, ...]
    confidence: float
    choose_s_when_upper_bound_at_least: float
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
        primary_metric=str(raw["primary_metric"]),
        secondary_metrics=tuple(str(name) for name in raw["secondary_metrics"]),
        confidence=float(decision["confidence"]),
        choose_s_when_upper_bound_at_least=float(decision["choose_s_when_upper_bound_at_least"]),
        results_md=root / str(output["results_md"]),
        results_json=root / str(output["results_json"]),
        config_sha256=hashlib.sha256(raw_bytes).hexdigest(),
        demo_config_sha256=hashlib.sha256(demo_config.read_bytes()).hexdigest(),
    )
    if settings.evaluation_split == SPLIT_TEST:
        raise ValueError("the learner comparison never reads the test split")
    return settings


def paired_comparison(
    s_values: list[float] | np.ndarray,
    t_values: list[float] | np.ndarray,
    confidence: float,
    choose_s_threshold: float,
) -> dict[str, Any]:
    """Paired S minus T difference per seed with a two-sided t interval and the decision on its upper bound."""
    s_array = np.asarray(s_values, dtype=float)
    t_array = np.asarray(t_values, dtype=float)
    if s_array.shape != t_array.shape or s_array.ndim != 1:
        raise ValueError("per-seed values of both learners must be equal-length vectors")
    if s_array.size < MIN_SEEDS_FOR_INTERVAL:
        raise ValueError(f"at least {MIN_SEEDS_FOR_INTERVAL} seeds are needed for an interval")
    difference = s_array - t_array
    mean = float(np.mean(difference))
    half_width = float(
        student_t.ppf(0.5 + confidence / 2.0, df=difference.size - 1)
        * np.std(difference, ddof=1)
        / np.sqrt(difference.size)
    )
    upper = mean + half_width
    return {
        "s_values": s_array.tolist(),
        "t_values": t_array.tolist(),
        "differences": difference.tolist(),
        "mean_difference": mean,
        "ci_low": mean - half_width,
        "ci_high": upper,
        "confidence": confidence,
        "seeds_s_at_least_t": int(np.sum(s_array >= t_array)),
        "decision": DECISION_S if upper >= choose_s_threshold else DECISION_T,
    }


def _stat(values: list[float]) -> dict[str, float]:
    array = np.asarray(values, dtype=float)
    return {"mean": float(np.mean(array)), "min": float(np.min(array)), "max": float(np.max(array))}


def _seed_fixture(train: TrainSettings, index: int):
    return train.fixture if index == 0 else seeded_fixture(train.fixture, index, train.seed_stride)


def evaluate_seeds(settings: ComparisonSettings, train: TrainSettings) -> list[dict[str, Any]]:
    orders = load_demo_orders(train.fixture.demo_export_dir)
    customer_refs = load_customer_refs(train.fixture.demo_export_dir)
    booster = BoosterSettings(
        params=train.booster_params,
        early_stopping_rounds=train.early_stopping_rounds,
        max_rounds=train.max_rounds,
    )
    rows: list[dict[str, Any]] = []
    for index in range(train.seed_count):
        fixture = _seed_fixture(train, index)
        primary = build_fixture(orders, customer_refs, fixture)
        panel = stack_training_rows(orders, customer_refs, fixture, primary)
        train_arrays = split_arrays(panel, SPLIT_TRAIN)
        stop_arrays = split_arrays(primary, SPLIT_VALIDATION_MODEL)
        scored = primary.loc[primary["split"] == settings.evaluation_split]
        features = feature_matrix(scored)
        effect = scored["effect"].to_numpy(dtype=float)
        arm = scored["arm"].to_numpy(dtype=int)
        outcome = scored["outcome"].to_numpy(dtype=int)
        persuadable = (scored["segment"] == "persuadable").to_numpy()
        entry: dict[str, Any] = {"seed": index}
        for name, learner in zip(LEARNER_NAMES, (SLearner(), TLearner()), strict=True):
            rounds = learner.fit(train_arrays, stop_arrays, OUTCOME, booster)
            score = learner.score(features).astype(float)
            entry[name] = {
                "rounds": rounds,
                "metrics": point_metrics(score, effect, arm, outcome, persuadable, train.top_share),
            }
        rows.append(entry)
        primary_name = settings.primary_metric
        print(
            f"{LOG_PREFIX} seed {index} {primary_name} "
            f"s={entry['s_learner']['metrics'][primary_name]:.4f} t={entry['t_learner']['metrics'][primary_name]:.4f}",
            flush=True,
        )
    return rows


def summarize_comparison(settings: ComparisonSettings, seed_rows: list[dict[str, Any]]) -> dict[str, Any]:
    comparisons: dict[str, Any] = {}
    learners: dict[str, Any] = {name: {"metrics": {}} for name in LEARNER_NAMES}
    for metric in settings.metrics:
        comparisons[metric] = paired_comparison(
            [row["s_learner"]["metrics"][metric] for row in seed_rows],
            [row["t_learner"]["metrics"][metric] for row in seed_rows],
            settings.confidence,
            settings.choose_s_when_upper_bound_at_least,
        )
        for name in LEARNER_NAMES:
            learners[name]["metrics"][metric] = _stat([row[name]["metrics"][metric] for row in seed_rows])
    for name in LEARNER_NAMES:
        learners[name]["rounds_per_seed"] = [row[name]["rounds"] for row in seed_rows]
    return {
        "decision": comparisons[settings.primary_metric]["decision"],
        "comparisons": comparisons,
        "learners": learners,
    }


def _rule_text(settings: ComparisonSettings) -> str:
    return (
        f"S-learner is chosen when the upper bound of the {settings.confidence:.0%} two-sided t interval of the mean "
        f"paired difference (S minus T) of `{settings.primary_metric}` is at least "
        f"{settings.choose_s_when_upper_bound_at_least:g}; otherwise the T-learner is kept."
    )


def render_report(settings: ComparisonSettings, seed_rows: list[dict[str, Any]], summary: dict[str, Any]) -> str:
    primary = summary["comparisons"][settings.primary_metric]
    lines = [
        "# S-learner against T-learner on the crm_uplift fixture",
        "",
        f"> {NOTE}",
        "",
        f"- Evaluation split: `{settings.evaluation_split}`. Seeds: {len(seed_rows)} (seed 0 is the primary fixture).",
        f"- Primary metric: `{settings.primary_metric}`. Secondary metrics are reported and do not decide.",
        "",
        f"## Per-seed `{settings.primary_metric}`",
        "",
        "| Seed | S-learner | T-learner | S minus T |",
        "|---|---|---|---|",
    ]
    for row, s_value, t_value, diff in zip(
        seed_rows, primary["s_values"], primary["t_values"], primary["differences"], strict=True
    ):
        lines.append(f"| {row['seed']} | {s_value:.4f} | {t_value:.4f} | {diff:+.4f} |")
    lines += [
        "",
        "## Summary over seeds",
        "",
        "| Metric | S mean | T mean | Mean S minus T | "
        f"{settings.confidence:.0%} interval | Seeds S >= T |",
        "|---|---|---|---|---|---|",
    ]
    for metric in settings.metrics:
        item = summary["comparisons"][metric]
        s_mean = summary["learners"]["s_learner"]["metrics"][metric]["mean"]
        t_mean = summary["learners"]["t_learner"]["metrics"][metric]["mean"]
        lines.append(
            f"| {metric} | {s_mean:.4f} | {t_mean:.4f} | {item['mean_difference']:+.4f} | "
            f"[{item['ci_low']:+.4f}, {item['ci_high']:+.4f}] | {item['seeds_s_at_least_t']}/{len(seed_rows)} |"
        )
    lines += [
        "",
        "## Decision",
        "",
        f"- Rule: {_rule_text(settings)}",
        f"- Upper bound of the primary interval: {primary['ci_high']:+.4f}.",
        f"- Decision: **{summary['decision']}**.",
        "",
        f"- {NOTE}",
        "",
    ]
    return "\n".join(lines)


def run(config_path: Path, root: Path = ML_ROOT) -> dict[str, Any]:
    settings = load_comparison_settings(config_path, root)
    train = load_train_settings(settings.demo_config, root)
    seed_rows = evaluate_seeds(settings, train)
    summary = summarize_comparison(settings, seed_rows)
    result = {
        "evaluation_split": settings.evaluation_split,
        "primary_metric": settings.primary_metric,
        "secondary_metrics": list(settings.secondary_metrics),
        "confidence": settings.confidence,
        "choose_s_when_upper_bound_at_least": settings.choose_s_when_upper_bound_at_least,
        "config_sha256": settings.config_sha256,
        "demo_config_sha256": settings.demo_config_sha256,
        "seeds": seed_rows,
        **summary,
    }
    write_json(settings.results_json, result)
    settings.results_md.parent.mkdir(parents=True, exist_ok=True)
    settings.results_md.write_text(render_report(settings, seed_rows, summary), encoding="utf-8", newline="\n")
    return result


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Compare the S-learner and T-learner on the crm_uplift fixture.")
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG, help="Path to the comparison config")
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    result = run(config)
    print(f"{LOG_PREFIX} done decision={result['decision']}", flush=True)


if __name__ == "__main__":
    main()
