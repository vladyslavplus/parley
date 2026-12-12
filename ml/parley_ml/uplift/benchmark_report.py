"""Aggregation and report of the ``crm_uplift`` benchmark: scenario tables, paired differences, Holm-adjusted primary
comparisons, baseline quality and the generator check. Reads the per-scenario result files; fits nothing."""

from __future__ import annotations

import csv
import json
from collections import defaultdict
from typing import TYPE_CHECKING, Any, Final

import numpy as np

from parley_ml.evaluation.multiplicity import holm_adjust, normal_two_sided_p
from parley_ml.evaluation.uplift_suite import METRIC_DIRECTION, METRIC_KEYS, percentile_interval

if TYPE_CHECKING:
    from parley_ml.uplift.benchmark import BenchmarkSettings

TABLE_METRICS: Final[tuple[str, ...]] = ("pehe", "policy_value_top", "share_of_perfect_gain", "spearman_true_effect")
FACTORS: Final[tuple[tuple[str, str], ...]] = (
    ("ate", "ATE"),
    ("heterogeneity", "Heterogeneity"),
    ("control_share", "Control share"),
    ("sample", "Sample size"),
)
NOTE: Final = (
    "Semi-synthetic benchmark: real covariates, real baseline outcomes, a simulated effect of known size. The numbers "
    "compare learners under stated conditions; they are not an effect estimate of any message."
)


def _draws(result: dict[str, Any], learner: str, key: str) -> np.ndarray:
    return np.asarray(result["learners"][learner]["metrics"][key]["draws"], dtype=float)


def _mean(result: dict[str, Any], learner: str, key: str) -> float:
    return float(result["learners"][learner]["metrics"][key]["mean"])


def aggregate(results: list[dict[str, Any]], learner: str, key: str) -> dict[str, float | None]:
    """Mean over scenarios of a learner's metric; the interval averages the scenarios' paired bootstrap draws."""
    draws = np.mean([_draws(item, learner, key) for item in results], axis=0)
    low, high = percentile_interval(draws)
    return {"mean": float(np.mean([_mean(item, learner, key) for item in results])), "ci_low": low, "ci_high": high}


def paired(results: list[dict[str, Any]], candidate: str, baseline: str, key: str) -> dict[str, float | None]:
    """Mean over scenarios of ``candidate - baseline``, with the bootstrap interval, standard error and a normal p-value."""
    draws = np.mean([_draws(item, candidate, key) - _draws(item, baseline, key) for item in results], axis=0)
    differences = [_mean(item, candidate, key) - _mean(item, baseline, key) for item in results]
    mean = float(np.mean(differences))
    low, high = percentile_interval(draws)
    error = float(np.std(draws, ddof=1))
    direction = METRIC_DIRECTION[key]
    better = sum(1 for value in differences if (value > 0 if direction >= 0 else value < 0))
    return {
        "mean": mean,
        "ci_low": low,
        "ci_high": high,
        "standard_error": error,
        "p_value": normal_two_sided_p(mean, error),
        "cells": len(differences),
        "candidate_better_cells": better,
    }


def _fmt(value: float | None, digits: int = 4) -> str:
    return "n/a" if value is None or not np.isfinite(value) else f"{value:.{digits}f}"


def _signed(value: float | None, digits: int = 4) -> str:
    return "n/a" if value is None or not np.isfinite(value) else f"{value:+.{digits}f}"


def _interval(item: dict[str, float | None], digits: int = 4) -> str:
    return f"{_fmt(item['mean'], digits)} [{_fmt(item['ci_low'], digits)}, {_fmt(item['ci_high'], digits)}]"


def _signed_interval(item: dict[str, float | None], digits: int = 4) -> str:
    return f"{_signed(item['mean'], digits)} [{_signed(item['ci_low'], digits)}, {_signed(item['ci_high'], digits)}]"


def _by_family(results: list[dict[str, Any]]) -> dict[str, list[dict[str, Any]]]:
    grouped: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for item in results:
        grouped[item["cell"]["family"]].append(item)
    return dict(grouped)


def primary_comparisons(settings: "BenchmarkSettings", results: list[dict[str, Any]]) -> list[dict[str, Any]]:
    """The pre-registered list (candidate x metric x family) with Holm-adjusted p-values and a significance flag."""
    rows = []
    for family, items in _by_family(results).items():
        for candidate in settings.candidates:
            for key in settings.primary_metrics:
                stats = paired(items, candidate, settings.baseline_learner, key)
                rows.append({"family": family, "candidate": candidate, "metric": key, **stats})
    adjusted = holm_adjust([row["p_value"] for row in rows])
    for row, value in zip(rows, adjusted, strict=True):
        row["p_holm"] = value
        row["significant"] = bool(value < settings.alpha)
    return rows


def _verdict(row: dict[str, Any], baseline: str) -> str:
    if not row["significant"]:
        return "no difference shown"
    direction = METRIC_DIRECTION[row["metric"]]
    candidate_better = (row["mean"] > 0) == (direction >= 0)
    return f"{row['candidate']} better" if candidate_better else f"{baseline} better"


def write_csv(settings: "BenchmarkSettings", results: list[dict[str, Any]]) -> None:
    columns = ["scenario", "cell_id", "family", "ate", "heterogeneity", "control_share", "sample", "learner"]
    for key in METRIC_KEYS:
        columns += [key, f"{key}_ci_low", f"{key}_ci_high"]
    columns += ["ipw_policy_value", "achieved_ate", "achieved_heterogeneity", "negative_share", "tau_min", "tau_max"]
    settings.results_csv.parent.mkdir(parents=True, exist_ok=True)
    with settings.results_csv.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.writer(handle, lineterminator="\n")
        writer.writerow(columns)
        for item in results:
            cell, achieved = item["cell"], item["effect"]["achieved"]
            for learner, data in item["learners"].items():
                row: list[Any] = [
                    item["scenario"], cell["id"], cell["family"], cell["ate"], cell["heterogeneity"],
                    cell["control_share"], cell["sample"], learner,
                ]
                for key in METRIC_KEYS:
                    metric = data["metrics"][key]
                    row += [metric["mean"], metric["ci_low"], metric["ci_high"]]
                row += [
                    data["ipw_policy_value"], achieved["ate"], achieved["heterogeneity"], achieved["negative_share"],
                    achieved["tau_min"], achieved["tau_max"],
                ]
                writer.writerow(row)


LEGACY_LEARNERS: Final[tuple[str, ...]] = ("s_learner", "t_learner")


def _hashed_files(settings: "BenchmarkSettings") -> str:
    if settings.tuned_path is not None:
        return "benchmark config + generator config + tuned parameters"
    return "benchmark config + generator config"


def _config_name(settings: "BenchmarkSettings") -> str:
    try:
        return settings.config_path.relative_to(settings.root).as_posix()
    except ValueError:
        return settings.config_path.name


def _scope_note(settings: "BenchmarkSettings") -> str:
    if tuple(settings.learners) == LEGACY_LEARNERS:
        return (
            "- Only learners listed in the config are compared; X-, DR- and ensemble learners come in a later block and start a "
            "new pre-registered procedure."
        )
    return (
        "- Only the learners listed in the config are compared, with the settings the config states (shared or tuned). "
        "A calibrated learner differs from its base only by the isotonic map of its arm probabilities, fitted on the "
        "validation rows that also stop the boosters (a small overlap, accepted and stated here)."
    )


ABORTED_ATTEMPT_NOTE: Final = (
    "First attempt aborted at 3/80 cells because of a scoring bug in the protocol code: the uplift of X, DR and the "
    "ensemble was taken as the arm difference instead of their effect model. Procedure unchanged; the cells of the aborted "
    "attempt were deleted and every cell is recomputed. The access log lists both attempts."
)


def _aborted_attempts(settings: "BenchmarkSettings") -> int:
    """Attempts in the test-access log that never completed (opened the test split, then stopped)."""
    if not settings.test_access.exists():
        return 0
    log = json.loads(settings.test_access.read_text(encoding="utf-8"))
    return sum(1 for attempt in log.get("attempts", []) if attempt.get("outcome") != "completed")


def render_report(
    settings: "BenchmarkSettings", metadata: dict[str, Any], results: list[dict[str, Any]], wall_seconds: float
) -> str:
    generator = settings.generator
    learners = list(settings.learners)
    families = _by_family(results)
    baseline = metadata["baseline"]
    comparisons = primary_comparisons(settings, results)
    cell_seconds = sum(item["seconds"] for item in results)
    lines = [
        "# crm_uplift benchmark: learners on the generator grid",
        "",
        f"> {NOTE}",
        "",
    ]
    if _aborted_attempts(settings):
        lines += [f"> Disclosure: {ABORTED_ATTEMPT_NOTE}", ""]
    lines += [
        "## Setup",
        "",
        f"- Procedure hash ({_hashed_files(settings)}): `{settings.config_sha256}`. The configs were written and "
        "frozen before any learner was fit. Generator values were never changed after model results were seen.",
        f"- Scenarios: {len(results)} cells = families {list(generator.grid_families)} x ATE {list(generator.grid_ates)} x "
        f"heterogeneity {generator.heterogeneity_levels} (std of the true effect / ATE) x control share "
        f"{list(generator.grid_control_shares)} x sample {generator.sample_levels} (share of customers kept). The "
        f"pre-registered product scenario is the cell `{generator.product.cell_id}`.",
        f"- Data: monthly panel, {metadata['rows']} rows of {metadata['customers']} customers, snapshots "
        f"{metadata['snapshots'][0][:10]} to {metadata['snapshots'][-1][:10]} ({len(metadata['snapshots'])}), outcome = "
        f"real purchase in {metadata['outcome_window_days']} days, real baseline rate {metadata['baseline_rate']:.4f}.",
        f"- Protocol: {settings.repeats} repeats of customer-level {settings.folds}-fold cross-fitting (new split, outcome and "
        f"booster seeds per repeat; validation share {settings.validation_share:.0%} of the training customers stops the "
        f"boosters; XGBoost with subsample {settings.booster_params['subsample']} and colsample_bytree "
        f"{settings.booster_params['colsample_bytree']}). Every row is predicted out of fold in every repeat; metrics use "
        f"all rows and are averaged over repeats. Learners: {', '.join(f'`{name}`' for name in learners)}.",
        f"- Intervals: 95 % percentile intervals of {settings.bootstrap_replicates} customer-level Poisson bootstrap draws "
        "(all rows of a customer share one weight), the same draws for every learner, so differences are paired. They cover "
        "data sampling given the fitted predictions; the repeat standard deviation in the CSV shows the training variation.",
        f"- Top share of the policy metrics: {settings.top_share:.0%}. Metrics are per contact (probability points / 100): "
        "`pehe` is the root mean squared error of the predicted effect (lower is better), `policy_value_top` the incremental "
        "conversions per contact of treating the top share (true effect), `share_of_perfect_gain` the gain of the top share "
        "over the mean effect relative to the oracle top share, `spearman_true_effect` the rank correlation with the true "
        "effect. All metric keys are in the CSV.",
        f"- Compute: wall time {wall_seconds / 60:.1f} min, {cell_seconds / 60:.1f} scenario-minutes on "
        f"{settings.workers} workers x {settings.nthread} threads.",
        "",
        "## Baseline model p0 (component of the generator)",
        "",
        f"Out-of-fold XGBoost of the real outcome, cross-fitted by customer ({generator.baseline.folds} folds, fixed settings, "
        "not tuned against any downstream metric). The generator treats it as the true baseline probability.",
        "",
        f"- AUC {baseline['auc']:.4f}; log loss {baseline['log_loss']:.4f} (prevalence-only {baseline['log_loss_prevalence']:.4f}); "
        f"Brier {baseline['brier']:.4f} (prevalence-only {baseline['brier_prevalence']:.4f}); expected calibration error "
        f"{baseline['expected_calibration_error']:.4f}; mean predicted {baseline['mean_predicted']:.4f} vs observed "
        f"{baseline['prevalence']:.4f}.",
        "",
        "| Bin (low to high p0) | Rows | Mean predicted | Observed rate |",
        "|---|---|---|---|",
    ]
    for item in baseline["calibration"]:
        lines.append(f"| {item['bin']} | {item['rows']} | {item['predicted']:.4f} | {item['observed']:.4f} |")
    lines += [
        "",
        "## Generator check: achieved against target",
        "",
        f"Targets are solved per scenario (tolerance ATE {generator.ate_tolerance:g} absolute, heterogeneity "
        f"{generator.heterogeneity_tolerance:.0%} relative). Negative share is the share of rows with a negative true effect.",
        "",
        "| Family | Scenarios | Max abs ATE error | Max rel. heterogeneity error | Negative share (min..max) | tau min | tau max | All met |",
        "|---|---|---|---|---|---|---|---|",
    ]
    for family, items in families.items():
        achieved = [item["effect"]["achieved"] for item in items]
        met = all(
            abs(a["ate_error"]) <= generator.ate_tolerance
            and abs(a["heterogeneity_relative_error"]) <= generator.heterogeneity_tolerance
            for a in achieved
        )
        lines.append(
            f"| {family} | {len(items)} | {max(abs(a['ate_error']) for a in achieved):.2e} | "
            f"{max(abs(a['heterogeneity_relative_error']) for a in achieved):.2e} | "
            f"{min(a['negative_share'] for a in achieved):.3f}..{max(a['negative_share'] for a in achieved):.3f} | "
            f"{min(a['tau_min'] for a in achieved):.3f} | {max(a['tau_max'] for a in achieved):.3f} | "
            f"{'yes' if met else 'NO'} |"
        )
    lines += [
        "",
        f"## Primary comparisons (pre-registered, Holm-adjusted; alpha {settings.alpha:g})",
        "",
        f"Paired difference `candidate - {settings.baseline_learner}` averaged over the scenarios of a family. The p-value "
        "is a two-sided normal test of the difference against its customer-bootstrap standard error; the Holm adjustment "
        f"covers all {len(comparisons)} comparisons of this table. Scenarios of a family share the same customers, so the "
        "standard error treats them as independent, which understates it; read borderline results with care.",
        "",
        "| Family | Candidate | Metric | Difference [95 % interval] | Cells candidate better | p | p (Holm) | Result |",
        "|---|---|---|---|---|---|---|---|",
    ]
    for row in comparisons:
        lines.append(
            f"| {row['family']} | {row['candidate']} | {row['metric']} | {_signed_interval(row, 5)} | "
            f"{row['candidate_better_cells']}/{row['cells']} | {_fmt(row['p_value'], 4)} | {_fmt(row['p_holm'], 4)} | "
            f"{_verdict(row, settings.baseline_learner)} |"
        )
    lines += [
        "",
        "## Learners per family (mean over the family's scenarios, descriptive)",
        "",
        "| Family | Metric | " + " | ".join(learners) + " |",
        "|---|---|" + "---|" * len(learners),
    ]
    for family, items in families.items():
        for key in TABLE_METRICS:
            cells = " | ".join(_interval(aggregate(items, name, key), 5) for name in learners)
            lines.append(f"| {family} | {key} | {cells} |")
    lines += ["", "## Paired differences by family (descriptive; all metrics, `candidate - baseline`)", ""]
    for candidate in settings.candidates:
        lines += [
            f"`{candidate} - {settings.baseline_learner}`",
            "",
            "| Family | " + " | ".join(METRIC_KEYS) + " |",
            "|---|" + "---|" * len(METRIC_KEYS),
        ]
        for family, items in families.items():
            cells = " | ".join(_signed(paired(items, candidate, settings.baseline_learner, key)["mean"], 4) for key in METRIC_KEYS)
            lines.append(f"| {family} | {cells} |")
        lines.append("")
    lines += ["## Paired differences by scenario factor (descriptive, mean over the cells with that level)", ""]
    for candidate in settings.candidates:
        lines += [
            f"`{candidate} - {settings.baseline_learner}`",
            "",
            "| Factor | Level | " + " | ".join(f"{key} [95 % interval]" for key in settings.primary_metrics) + " |",
            "|---|---|" + "---|" * len(settings.primary_metrics),
        ]
        for attribute, label in FACTORS:
            for level in sorted({item["cell"][attribute] for item in results}, key=str):
                subset = [item for item in results if item["cell"][attribute] == level]
                cells = " | ".join(
                    _signed_interval(paired(subset, candidate, settings.baseline_learner, key), 5)
                    for key in settings.primary_metrics
                )
                lines.append(f"| {label} | {level} | {cells} |")
        lines.append("")
    lines += ["## Scenarios (mean over repeats, 95 % customer-bootstrap intervals)", ""]
    for family, items in families.items():
        header = ["ATE", "Het.", "Control", "Sample"]
        for key in TABLE_METRICS:
            header += [f"{key} {name}" for name in learners]
        lines += [
            f"### {family}",
            "",
            "| " + " | ".join(header) + " |",
            "|" + "---|" * len(header),
        ]
        for item in items:
            cell = item["cell"]
            marker = " (product)" if item["scenario"] == "product" else ""
            row = [f"{cell['ate']:g}", cell["heterogeneity"], f"{cell['control_share']:g}", f"{cell['sample']}{marker}"]
            for key in TABLE_METRICS:
                for name in learners:
                    metric = item["learners"][name]["metrics"][key]
                    row.append(_interval({"mean": metric["mean"], "ci_low": metric["ci_low"], "ci_high": metric["ci_high"]}, 4))
            lines.append("| " + " | ".join(row) + " |")
        lines.append("")
    lines += [
        "## Limits",
        "",
        f"- One population: Online Retail II (UK gift wholesaler, 2009-2011), {metadata['customers']} customers. Conclusions "
        "hold for these conditions, not for every CRM.",
        "- The true effect is a smooth function of the same eight features the learners see, with the individual baseline "
        "taken from a model of the real outcome; the generator treats that baseline as the truth, so the real Y0 is only "
        "approximately calibrated to it (see the baseline table).",
        "- The rows of one customer in different months are correlated; the customer bootstrap respects that. Scenarios of "
        "one family share the same customers and baseline, so family-level standard errors are optimistic.",
        "- Out-of-fold predictions of different folds are pooled for ranking; the folds use different models.",
        _scope_note(settings),
        "",
        "## Reproduce",
        "",
        "```bash",
        f"uv run --directory ml --group train python -m parley_ml.uplift.benchmark --config {_config_name(settings)}",
        "```",
        "",
        "A rerun or a resume under the same configs needs `--reproduce` and is recorded in the test-access log; changed "
        "configs are refused.",
        "",
    ]
    return "\n".join(lines)


def write_report(
    settings: "BenchmarkSettings", metadata: dict[str, Any], results: list[dict[str, Any]], wall_seconds: float
) -> None:
    settings.results_md.parent.mkdir(parents=True, exist_ok=True)
    settings.results_md.write_text(render_report(settings, metadata, results, wall_seconds), encoding="utf-8", newline="\n")
    write_csv(settings, results)
