"""Report of the RQ1 protocol, rebuilt from stored results only.

Reads the CV repeat metrics and the test results, writes the markdown report and the long-format CSV. It never opens the test
split and never writes the access log (it reads the log only to state how many openings were recorded).

Confirmatory family: the pre-registered comparisons on the test split only (Holm-adjusted). The CV tables are descriptive, the
selection record of the tuned learners; their Holm column is not computed.
"""

from __future__ import annotations

import csv
import json
import math
from pathlib import Path
from typing import Any, Final

import numpy as np

from parley_ml.evaluation.intervals import interval
from parley_ml.evaluation.multiplicity import holm_adjust
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.rq1_config import RESPONSE_LEARNER, Rq1Protocol
from parley_ml.uplift.rq1_metrics import (
    AUUC_KEY,
    CALIBRATION_KEY,
    LOWER_IS_BETTER,
    QINI_KEY,
    metric_keys,
    repeat_difference,
    split_difference,
)
from parley_ml.uplift.rq1_protocol import METRICS_FILE, TEST_DIR
from parley_ml.uplift.test_access import ATTEMPT_FIELD, REASON_FIELD
from parley_ml.uplift.test_access import read_access as read_access_log

NOT_APPLICABLE: Final = "n/a"
PURPOSE_FIELD: Final = "purpose"
# Count-scaled metrics (absolute, not rates): 4 decimals. Every other metric is a rate: 3 significant digits.
ABSOLUTE_METRICS: Final = frozenset({QINI_KEY, AUUC_KEY})
ABSOLUTE_DIGITS: Final = 4
SIGNIFICANT_DIGITS: Final = 3
P_VALUE_DIGITS: Final = 4
PREREGISTERED_NOTE: Final = (
    "Confirmatory family: the comparisons listed in configs/rq1_protocol.yaml, on the primary metric of the primary outcome, "
    "on the test split only, Holm-adjusted at alpha = {alpha}. Comparisons that involve only S, T and the response model are "
    "not independent of the earlier readings of these rows (the previous protocol read them); comparisons that involve X, DR "
    "or the ensemble are new. The cross-validation tables are descriptive (the selection record of the tuned learners); their "
    "Holm column is not computed and shows '-'."
)
QINI_AUUC_NOTE: Final = (
    "Qini and AUUC are absolute (count-scaled, causalml convention); compare them within one table, not between CV and test."
)
METHOD_NOTES: Final[tuple[str, ...]] = (
    "Tuning candidate 0 of each component is the old validation-grid winner, and the validation rows are later part of the CV "
    "universe: the CV carries hyperparameter-level information from them. The CV is descriptive and no test row is used for any "
    "choice, so the test is unaffected.",
    "The test bootstrap resamples test rows only, so test intervals are conditional on the fitted models (one refit per "
    "learner, no training variation). The CV standard error has no Nadeau-Bengio training-set term, which is acceptable "
    "because the CV is descriptive.",
)
CRITEO_NOTE: Final = (
    "Criteo features are anonymized: the results validate the method under this experiment's conditions, not CRM field "
    "mappings. Criteo stays research only (CC BY-NC-SA 4.0; never used in the product)."
)
STATISTICS_NOTE: Final = (
    "Confirmatory decisions use only the Holm-adjusted p-values of the primary family ({outcome} outcome, {metric} metric, "
    "test split). Every other p-value and every interval is descriptive. Test intervals are percentile intervals of the "
    "bootstrap replicates while p-values are normal p-values from the bootstrap standard error, so the two can disagree when "
    "the replicate distribution is skewed."
)
CALIBRATION_INTERVAL_NOTE: Final = (
    "The decile calibration MAE interval is the spread of the bootstrap replicates of an absolute-error statistic, which is "
    "biased upward under resampling: the point estimate can lie below its interval. It is not a confidence interval for the MAE."
)
NO_TRUE_EFFECT_NOTE: Final = (
    "Criteo has no true individual effect: every metric uses observed outcomes (IPW and DR policy values with the known "
    "treated share, decile calibration). The response model ranks by response probability, not by uplift."
)
RESPONSE_CALIBRATION_NOTE: Final = (
    "Decile calibration is n/a for the response model: its score is a response probability, not an uplift, so predicted "
    "against observed uplift per decile is not a calibration of it."
)
ISOTONIC_NOTE: Final = (
    "Isotonic calibration is not a candidate: the generator benchmark (ml/results/crm_uplift_learners_benchmark.md) showed it "
    "worse than the uncalibrated learner in every scenario family."
)
METRIC_TITLES: Final[dict[str, str]] = {
    "qini_coefficient": "Qini coefficient",
    "auuc": "AUUC",
    CALIBRATION_KEY: "Decile calibration MAE (probability)",
}


def _title(key: str) -> str:
    if key in METRIC_TITLES:
        return METRIC_TITLES[key]
    if key.startswith("uplift_top_"):
        return f"Uplift @ top {key.rsplit('_', 1)[1]} %"
    if key.startswith("ipw_policy_top_"):
        return f"IPW policy value @ top {key.rsplit('_', 1)[1]} %"
    if key.startswith("dr_policy_top_"):
        return f"DR policy value @ top {key.rsplit('_', 1)[1]} %"
    return key


def _fmt(value: float | None, digits: int = 4) -> str:
    if value is None or not np.isfinite(value):
        return NOT_APPLICABLE
    return f"{value:.{digits}f}"


def _fmt_rate(value: float) -> str:
    """Significant digits in fixed-point notation (no exponent): 0.0517, 0.00812, 0.0000691."""
    if value == 0:
        return "0"
    decimals = max(0, SIGNIFICANT_DIGITS - 1 - math.floor(math.log10(abs(value))))
    return f"{value:.{decimals}f}"


def _fmt_metric(value: float | None, key: str) -> str:
    """One value of a metric: fixed decimals for Qini and AUUC, significant digits for the rate-scale metrics."""
    if key in ABSOLUTE_METRICS:
        return _fmt(value, ABSOLUTE_DIGITS)
    if value is None or not np.isfinite(value):
        return NOT_APPLICABLE
    return _fmt_rate(value)


def _opening_phrase(openings: list[dict[str, Any]], completed: list[dict[str, Any]]) -> str:
    if len(openings) == 1:
        return "first opening under this procedure"
    return f"{len(openings)} openings recorded under this procedure (completed: {len(completed)})"


def _unopened_attempts(attempts: list[dict[str, Any]]) -> str:
    """Attempts of the access log that did not open the test split: number, purpose and the reason verbatim."""
    items = [
        f'#{attempt.get(ATTEMPT_FIELD, NOT_APPLICABLE)} {attempt.get(PURPOSE_FIELD, NOT_APPLICABLE)}: '
        f'"{attempt.get(REASON_FIELD, NOT_APPLICABLE)}"'
        for attempt in attempts
        if not attempt.get("opened_test_split")
    ]
    return "; ".join(items) if items else "none"


def _not_applicable(learner: str, key: str) -> bool:
    """Calibration has no meaning for the response model (its score is not an uplift)."""
    return key == CALIBRATION_KEY and learner == RESPONSE_LEARNER


def _pair_not_applicable(candidate: str, baseline: str, key: str) -> bool:
    return _not_applicable(candidate, key) or _not_applicable(baseline, key)


def _prior_openings(paths: tuple[Path, ...]) -> tuple[int, list[str]]:
    """Total openings of the same test rows in the earlier access logs, and one description line per log.

    A missing log counts as zero openings. Prior openings are reported only; they never block the run.
    """
    total = 0
    details: list[str] = []
    for path in paths:
        attempts = read_access_log(path)["attempts"] if path.exists() else []
        openings = [attempt for attempt in attempts if attempt.get("opened_test_split")]
        completed = [attempt for attempt in openings if attempt.get("outcome") == "completed"]
        total += len(openings)
        status = f"{len(openings)} openings, {len(completed)} completed" if path.exists() else "missing, 0 openings"
        label = f"{ML_ROOT.name}/{path.relative_to(ML_ROOT).as_posix()}" if path.is_relative_to(ML_ROOT) else path.as_posix()
        details.append(f"{label}: {status}")
    return total, details


def _load_cv(protocol: Rq1Protocol, outcome: str) -> list[dict[str, Any]]:
    repeats = []
    for repeat in range(protocol.cv_repeats):
        path = protocol.cv_dir / outcome / f"repeat_{repeat}" / METRICS_FILE
        if not path.exists():
            raise FileNotFoundError(f"{path} is missing; the CV is incomplete")
        repeats.append(json.loads(path.read_text(encoding="utf-8")))
    return repeats


def _load_test(protocol: Rq1Protocol, outcome: str) -> dict[str, Any] | None:
    path = protocol.final_dir / TEST_DIR / f"{outcome}.json"
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else None


def _cv_stack(repeats: list[dict[str, Any]], learner: str, key: str) -> tuple[np.ndarray, np.ndarray]:
    """(point per repeat, draws per repeat x replicate) of one learner and metric."""
    points = np.array([item["points"][learner][key] for item in repeats], dtype=np.float64)
    draws = np.array([item["draws"][learner][key] for item in repeats], dtype=np.float64)
    return points, draws


def _primary_p_values(comparisons: list[dict[str, Any]]) -> None:
    """Holm adjustment across the primary family (test split only), written into each comparison as ``p_holm``."""
    p_values = [item["p_value"] if np.isfinite(item["p_value"]) else 1.0 for item in comparisons]
    for item, adjusted in zip(comparisons, holm_adjust(p_values), strict=True):
        item["p_holm"] = adjusted


def _difference_row(item: dict[str, Any]) -> str:
    holm = item.get("p_holm")
    return (
        f"| {item['candidate']} - {item['baseline']} | {_title(item['metric'])} | "
        f"{_fmt_metric(item['estimate'], item['metric'])} | "
        f"[{_fmt_metric(item['ci_low'], item['metric'])}; {_fmt_metric(item['ci_high'], item['metric'])}] | "
        f"{_fmt(item['p_value'], P_VALUE_DIGITS)} | "
        f"{_fmt(holm, P_VALUE_DIGITS) if holm is not None else '-'} |"
    )


def _na_difference_row(candidate: str, baseline: str, key: str) -> str:
    return f"| {candidate} - {baseline} | {_title(key)} | n/a | n/a | n/a | - |"


def render(protocol: Rq1Protocol) -> None:
    keys = metric_keys(protocol)
    primary_key = protocol.primary_metric
    if primary_key not in keys:
        raise ValueError(f"primary.metric {primary_key!r} is not a metric of the protocol")
    report: list[str] = []
    csv_rows: list[dict[str, Any]] = []
    attempts = read_access_log(protocol.access_log)["attempts"] if protocol.access_log.exists() else []
    openings = [attempt for attempt in attempts if attempt.get("opened_test_split")]
    completed = [attempt for attempt in openings if attempt.get("outcome") == "completed"]
    opening_phrase = _opening_phrase(openings, completed)

    report.append("# RQ1 protocol results: uplift learners on Criteo Uplift v2.1")
    report.append("")
    report.append("Generated by `python -m parley_ml.uplift.rq1_protocol render` from stored results (no test split opened).")
    report.append("")
    prior_total, prior_details = _prior_openings(protocol.prior_access_logs)
    report.append(f"- The same test rows had {prior_total} prior openings under the previous protocol ({'; '.join(prior_details)}).")
    report.append(f"- Test split: {opening_phrase}.")
    unopened = _unopened_attempts(attempts)
    report.append(f"- Attempts under this procedure without a test opening: {unopened}.")
    report.append(f"- {PREREGISTERED_NOTE.format(alpha=protocol.alpha)}")
    report.append(f"- {QINI_AUUC_NOTE}")
    report.append(f"- {CRITEO_NOTE}")
    report.append(f"- {NO_TRUE_EFFECT_NOTE}")
    report.append(f"- {RESPONSE_CALIBRATION_NOTE}")
    report.append(f"- {ISOTONIC_NOTE}")
    report.append(f"- {STATISTICS_NOTE.format(outcome=protocol.primary_outcome, metric=_title(primary_key))}")
    report.append(f"- {CALIBRATION_INTERVAL_NOTE}")
    for note in METHOD_NOTES:
        report.append(f"- Method: {note}")
    report.append("")

    for outcome in protocol.outcomes:
        repeats = _load_cv(protocol, outcome)
        primary = outcome == protocol.primary_outcome
        report.append(f"## Cross-validation (descriptive): {outcome}")
        report.append("")
        report.append(
            f"{len(repeats)} repeats of {protocol.cv_folds}-fold cross-fitting over train + validation; "
            f"{repeats[0]['rows']} rows, treated share {repeats[0]['propensity']:.4f}. Values are the mean over repeats; "
            "the bracket is the 95 % interval whose standard error includes the between-repeat (training) variation."
        )
        report.append("")
        header = ["Learner"] + [_title(key) for key in keys]
        report.append("| " + " | ".join(header) + " |")
        report.append("|" + "---|" * len(header))
        for learner in protocol.learners:
            cells = [learner]
            for key in keys:
                if _not_applicable(learner, key):
                    cells.append(NOT_APPLICABLE)
                    csv_rows.append({"split": "cv", "outcome": outcome, "learner": learner, "metric": key, "estimate": "",
                                     "ci_low": "", "ci_high": "", "standard_error": "", "p_holm": "", "rows": repeats[0]["rows"]})
                    continue
                points, draws = _cv_stack(repeats, learner, key)
                summary = repeat_difference(points, np.zeros_like(points), draws, np.zeros_like(draws))
                cells.append(
                    f"{_fmt_metric(summary['estimate'], key)} [{_fmt_metric(summary['ci_low'], key)}; "
                    f"{_fmt_metric(summary['ci_high'], key)}]"
                )
                csv_rows.append(
                    {"split": "cv", "outcome": outcome, "learner": learner, "metric": key, "estimate": summary["estimate"],
                     "ci_low": summary["ci_low"], "ci_high": summary["ci_high"], "standard_error": summary["standard_error"],
                     "p_holm": "", "rows": repeats[0]["rows"]}
                )
            report.append("| " + " | ".join(cells) + " |")
        report.append("")

        report.append(f"### Paired differences, CV (descriptive), {outcome}")
        report.append("")
        report.append("| Candidate - baseline | Metric | Difference | 95 % CI | p | p (Holm) |")
        report.append("|---|---|---|---|---|---|")
        for key in keys:
            for pair in protocol.comparisons:
                if _pair_not_applicable(pair.candidate, pair.baseline, key):
                    report.append(_na_difference_row(pair.candidate, pair.baseline, key))
                    continue
                points_c, draws_c = _cv_stack(repeats, pair.candidate, key)
                points_b, draws_b = _cv_stack(repeats, pair.baseline, key)
                item = repeat_difference(points_c, points_b, draws_c, draws_b)
                item.update({"candidate": pair.candidate, "baseline": pair.baseline, "metric": key})
                report.append(_difference_row(item))
                csv_rows.append(
                    {"split": "cv_difference", "outcome": outcome, "learner": f"{pair.candidate} - {pair.baseline}",
                     "metric": key, "estimate": item["estimate"], "ci_low": item["ci_low"], "ci_high": item["ci_high"],
                     "standard_error": item["standard_error"], "p_holm": "", "rows": repeats[0]["rows"],
                     "p_value": item["p_value"]}
                )
        report.append("")

        test = _load_test(protocol, outcome)
        report.append(f"## Test split (confirmatory): {outcome}")
        report.append("")
        if test is None:
            report.append("Not scored yet (the final step has not completed for this outcome).")
            report.append("")
            continue
        report.append(
            f"{test['rows']} rows, treated {test['treated_rows']}; {opening_phrase}. Interval: percentile of "
            f"{protocol.bootstrap_replicates} paired Poisson row-bootstrap replicates."
        )
        report.append("")
        report.append("| Learner | " + " | ".join(_title(key) for key in keys) + " |")
        report.append("|" + "---|" * (len(keys) + 1))
        for learner in protocol.learners:
            cells = [learner]
            for key in keys:
                if _not_applicable(learner, key):
                    cells.append(NOT_APPLICABLE)
                    continue
                draws = np.asarray(test["draws"][learner][key], dtype=np.float64)
                low, high = interval(draws)
                cells.append(
                    f"{_fmt_metric(test['points'][learner][key], key)} [{_fmt_metric(low, key)}; {_fmt_metric(high, key)}]"
                )
                csv_rows.append(
                    {"split": "test", "outcome": outcome, "learner": learner, "metric": key,
                     "estimate": test["points"][learner][key], "ci_low": low, "ci_high": high,
                     "standard_error": float(np.std(draws, ddof=1)), "p_holm": "", "rows": test["rows"]}
                )
            report.append("| " + " | ".join(cells) + " |")
        report.append("")
        report.append(f"### Paired differences, test, {outcome}")
        report.append("")
        report.append("| Candidate - baseline | Metric | Difference | 95 % CI | p | p (Holm, primary family) |")
        report.append("|---|---|---|---|---|---|")
        for key in keys:
            comparisons = []
            for pair in protocol.comparisons:
                if _pair_not_applicable(pair.candidate, pair.baseline, key):
                    continue
                item = split_difference(
                    test["points"][pair.candidate][key],
                    test["points"][pair.baseline][key],
                    np.asarray(test["draws"][pair.candidate][key]),
                    np.asarray(test["draws"][pair.baseline][key]),
                )
                item.update({"candidate": pair.candidate, "baseline": pair.baseline, "metric": key})
                comparisons.append(item)
            if primary and key == primary_key:
                _primary_p_values(comparisons)
            for pair in protocol.comparisons:
                if _pair_not_applicable(pair.candidate, pair.baseline, key):
                    report.append(_na_difference_row(pair.candidate, pair.baseline, key))
            for item in comparisons:
                report.append(_difference_row(item))
                csv_rows.append(
                    {"split": "test_difference", "outcome": outcome, "learner": f"{item['candidate']} - {item['baseline']}",
                     "metric": key, "estimate": item["estimate"], "ci_low": item["ci_low"], "ci_high": item["ci_high"],
                     "standard_error": item["standard_error"],
                     "p_holm": "" if item.get("p_holm") is None else item["p_holm"], "rows": test["rows"],
                     "p_value": item["p_value"]}
                )
        report.append("")
        report.append("Boosting rounds of the final refit (early stopping on the held-out 10 %): " + json.dumps(test["rounds"]))
        report.append("")
        capped = {learner: items for learner, items in test.get("capped_boosters", {}).items() if items}
        report.append(
            "Boosters that reached max_rounds in the final refit: " + (json.dumps(capped) if capped else "none") + "."
        )
        report.append("")
        report.append(
            "Lower is better for: " + ", ".join(sorted(LOWER_IS_BETTER)) + ". All other metrics: higher is better."
        )
        report.append("")

    protocol.results_md.parent.mkdir(parents=True, exist_ok=True)
    protocol.results_md.write_text("\n".join(report) + "\n", encoding="utf-8", newline="\n")
    _write_csv(protocol.results_csv, csv_rows)
    print(f"wrote {protocol.results_md} and {protocol.results_csv}", flush=True)


def _write_csv(path: Path, rows: list[dict[str, Any]]) -> None:
    fields = ["split", "outcome", "learner", "metric", "estimate", "standard_error", "ci_low", "ci_high", "p_holm", "rows",
              "p_value"]
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields, lineterminator="\n")
        writer.writeheader()
        for row in rows:
            writer.writerow({field: row.get(field, "") for field in fields})
