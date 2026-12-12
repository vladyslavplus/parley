"""Train the served ``crm_uplift`` model on the pre-registered ``product`` scenario: one artifact and report per learner.

Pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real; the effect
of a message is simulated by ``crm_generator`` with a known individual size. Steps, in order, for every learner in
``model.learners`` (all learners see identical rows):
1. Generate the product scenario rows and split the customers: a fixed test part, and the development customers into
   train, ``validation_model`` (stops the boosters) and ``validation_selection`` (chooses the segment thresholds).
2. Fit the learner on train, early-stopped on ``validation_model``.
3. Choose the segment thresholds on ``validation_selection`` against the true labels of the generator, with a precision
   floor for do-not-disturb. The label is enabled only when the scenario has true do-not-disturb rows and a threshold
   reaches the floor on validation; otherwise the model never emits it.
4. Open the test split once per learner (recorded in that learner's access log) with everything frozen, compute the
   evaluation-contract metrics with customer-bootstrap intervals, curves and deciles, and write ``evaluation.json``.
5. Write ``<artifact root>/crm_uplift-<date>-<hash>/`` (boosters, manifest, evaluation) and the learner's report.

Which learner the service uses by default is not decided here: the learner comparison decides it on validation rows and
``configs/serving.yaml`` names it. No accuracy is claimed anywhere: the effect of one message on one person is never
observed, so an uplift model is judged by its ranking and by known-effect metrics.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.train_crm_demo --config configs/crm_uplift_demo.yaml
A rerun of the same configs opens the test split again only with ``--reproduce``; changed configs are refused.
"""

from __future__ import annotations

import argparse
import hashlib
import json
from dataclasses import dataclass
from datetime import date
from itertools import product
from pathlib import Path
from typing import Any, Final

import numpy as np
import pandas as pd
import yaml

from parley_ml.datasets.checksums import sha256_file, write_json
from parley_ml.evaluation.uplift_suite import (
    DECILES,
    METRIC_KEYS,
    PreparedScores,
    bootstrap_deciles,
    bootstrap_metrics,
    customer_weights,
    percentile_interval,
)
from parley_ml.features.crm import FEATURE_FIELDS
from parley_ml.serving.artifacts import (
    EVALUATION_FILE,
    MANIFEST_FILE,
    MANIFEST_SCHEMA_VERSION,
    UPLIFT_CALIBRATION_FILE,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_FILES,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_X,
    UPLIFT_LEARNERS,
)
from parley_ml.serving.scoring import segment_of as served_segment
from parley_ml.serving.settings import ML_ROOT
from parley_ml.serving.stub import refuse_stub_in_artifact_root
from parley_ml.uplift.benchmark import BenchmarkSettings, load_benchmark_settings, require_tuned
from parley_ml.uplift.crm_generator import (
    ARM_COLUMN,
    OUTCOME_COLUMN,
    P0_COLUMN,
    PRODUCT_SCENARIO,
    SEGMENT_LABELS,
    TAU_COLUMN,
    Scenario,
    build_scenario,
    load_or_build_base,
    true_segments,
    with_outcomes,
)
from parley_ml.uplift.crm_panel import CUSTOMER_COLUMN
from parley_ml.uplift.crm_protocol import booster_settings, fit_learner, learner_scores, predict_arms, scored_rows
from parley_ml.uplift.learners import (
    BOOSTER_FILE_BY_KEY,
    CALIBRATION_NONE,
    LearnerSpec,
    SLearner,
    TLearner,
    UpliftLearner,
    bind_tuned,
    learner_spec,
)
from parley_ml.uplift.test_access import check_access, hash_files, record_attempt, update_attempt

MODEL_NAME: Final = "crm_uplift"
PROVENANCE: Final = "semi_synthetic"
DATA_KIND: Final = "semi_synthetic"
LABEL: Final = "pipeline validation on semi-synthetic data, not an effect estimate"
HASH_CHARS: Final = 7
CHECK_PREFIX: Final = "[semi-synthetic pipeline check]"
SPLIT_TRAIN: Final = "train"
SPLIT_VALIDATION_MODEL: Final = "validation_model"
SPLIT_VALIDATION_SELECTION: Final = "validation_selection"
SPLIT_TEST: Final = "test"
SPLITS: Final[tuple[str, ...]] = (SPLIT_TRAIN, SPLIT_VALIDATION_MODEL, SPLIT_VALIDATION_SELECTION, SPLIT_TEST)
RULE_KEYS: Final[tuple[str, ...]] = (
    "do_not_disturb_uplift_below",
    "persuadable_uplift_at_least",
    "sure_thing_control_rate_at_least",
)
# An uplift is a probability difference, so it can never be below -1. A threshold of -1 can never match and is the
# manifest representation of "the do-not-disturb label is switched off".
DND_DISABLED_THRESHOLD: Final = -1.0
DND: Final = "do_not_disturb"
LEARNER_DESCRIPTIONS: Final[dict[str, str]] = {
    UPLIFT_LEARNER_S: "S-learner, one XGBoost booster over the treatment flag and the 8 features",
    UPLIFT_LEARNER_T: "T-learner, one XGBoost booster per arm over the 8 features",
    UPLIFT_LEARNER_X: "X-learner, arm outcome boosters and two imputed-effect boosters over the 8 features",
    UPLIFT_LEARNER_DR: "DR-learner, arm outcome boosters cross-fitted by customer and a booster on the doubly robust pseudo-outcome",
    UPLIFT_LEARNER_ENSEMBLE: "ensemble, the mean uplift of the S-, T-, X- and DR-learners",
}
CALIBRATION_DESCRIPTIONS: Final[dict[str, str]] = {
    "isotonic": "isotonic calibration of each arm probability, fitted on the validation rows of that arm",
}
LEARNER_PLACEHOLDER: Final = "{learner}"
SERVED_DEFAULT_NOTE: Final = (
    "- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits "
    "the version. This report does not choose it. The learner comparison chooses it on validation rows "
    "(`results/crm_uplift_learner_comparison.md`)."
)
REPORT_METRIC_LABELS: Final[dict[str, str]] = {
    "share_of_perfect_gain": "Share of the perfect gain in the top {share}",
    "spearman_true_effect": "Spearman correlation with the true effect",
    "pehe": "Root PEHE (predicted vs true effect, lower is better)",
    "ate_bias": "ATE bias (mean predicted minus mean true effect)",
    "policy_value_top": "Policy value of the top {share} (true conversions per contact)",
    "qini_expected": "Qini on expected outcomes (area over random)",
    "qini_observed": "Qini on observed outcomes (area over random)",
    "auuc_observed": "AUUC on observed outcomes (per contact)",
    "dr_policy_value": "DR policy value of the top {share} (observed outcomes)",
    "auc_persuadable": "AUC persuadable vs rest",
}


@dataclass(frozen=True)
class TrainSettings:
    root: Path
    benchmark: BenchmarkSettings
    specs: tuple[LearnerSpec, ...]  # one artifact per spec; tuned specs are bound to the frozen parameters in run()
    model_seed: int
    nthread: int
    test_share: float
    test_seed: int
    validation_share: float
    validation_selection_share: float
    split_seed: int
    outcome_seed: int
    grids: dict[str, tuple[float, ...]]
    dnd_precision_floor: float
    bootstrap_replicates: int
    bootstrap_seed: int
    random_reference_draws: int
    random_reference_seed: int
    trained_at: date
    artifact_root: Path
    results_md_template: str
    test_access_template: str
    config_sha256: str
    config_path: Path

    def results_md_path(self, learner: str) -> Path:
        return self.root / self.results_md_template.format(learner=learner)

    def test_access_path(self, learner: str) -> Path:
        return self.root / self.test_access_template.format(learner=learner)


@dataclass(frozen=True)
class FittedLearner:
    spec: LearnerSpec
    model: UpliftLearner
    rounds: dict[str, int]  # boosting rounds kept per booster key
    rules: dict[str, float]  # segment thresholds chosen on validation_selection
    selection: dict[str, Any]  # diagnostics of that choice

    @property
    def name(self) -> str:
        """The learner id: what reports and the evaluation file name (``t_learner_isotonic``)."""
        return self.spec.id


def _learner_template(raw: Any, key: str) -> str:
    template = str(raw)
    if LEARNER_PLACEHOLDER not in template:
        raise ValueError(f"artifact.{key} must contain {LEARNER_PLACEHOLDER} so that each learner gets its own file")
    return template


def _specs(raw: Any) -> tuple[LearnerSpec, ...]:
    if not isinstance(raw, list) or not raw:
        raise ValueError("model.learners must list at least one learner")
    specs = tuple(learner_spec(item) for item in raw)
    ids = [spec.id for spec in specs]
    if len(set(ids)) != len(ids):
        raise ValueError("model.learners must hold distinct learner ids")
    return specs


def load_train_settings(config_path: Path, root: Path = ML_ROOT) -> TrainSettings:
    raw = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    if str(raw["scenario"]) != PRODUCT_SCENARIO:
        raise ValueError(f"the served model trains on the {PRODUCT_SCENARIO!r} scenario, not {raw['scenario']!r}")
    split, selection, evaluation, artifact = raw["split"], raw["selection"], raw["evaluation"], raw["artifact"]
    benchmark_path = root / str(raw["benchmark_config"])
    benchmark = load_benchmark_settings(benchmark_path, root)
    validation_share = float(split["validation_share"])
    test_share = float(split["test_share"])
    if not 0.0 < validation_share < 1.0 or not 0.0 < test_share < 1.0:
        raise ValueError("split shares must be in (0, 1)")
    if not 0.0 < float(split["validation_selection_share"]) < 1.0:
        raise ValueError("validation_selection_share must be in (0, 1)")
    return TrainSettings(
        root=root,
        benchmark=benchmark,
        specs=_specs(raw["model"]["learners"]),
        model_seed=int(raw["model"]["seed"]),
        nthread=int(raw["model"]["nthread"]),
        test_share=test_share,
        test_seed=int(split["test_seed"]),
        validation_share=validation_share,
        validation_selection_share=float(split["validation_selection_share"]),
        split_seed=int(split["seed"]),
        outcome_seed=int(raw["outcome_seed"]),
        grids={key: tuple(float(value) for value in selection[key]) for key in RULE_KEYS},
        dnd_precision_floor=float(selection["do_not_disturb_precision_floor"]),
        bootstrap_replicates=int(evaluation["bootstrap_replicates"]),
        bootstrap_seed=int(evaluation["bootstrap_seed"]),
        random_reference_draws=int(evaluation["random_reference_draws"]),
        random_reference_seed=int(evaluation["random_reference_seed"]),
        trained_at=date.fromisoformat(str(artifact["trained_at"])),
        artifact_root=root / str(artifact["root"]),
        results_md_template=_learner_template(artifact["results_md"], "results_md"),
        test_access_template=_learner_template(artifact["test_access"], "test_access"),
        config_sha256=hash_files(
            config_path, benchmark_path, benchmark.generator_path, *_existing(benchmark.tuned_path)
        ),
        config_path=config_path,
    )


def _existing(path: Path | None) -> list[Path]:
    """The path as a one-item list when the file exists, else nothing (a file hashed only once it is frozen)."""
    return [path] if path is not None and path.exists() else []


def product_booster(settings: TrainSettings, seed: int | None = None):
    bench = settings.benchmark
    return booster_settings(
        bench.booster_params,
        settings.model_seed if seed is None else seed,
        settings.nthread,
        bench.early_stopping_rounds,
        bench.max_rounds,
        bench.regression,
    )


def assign_splits(frame: pd.DataFrame, settings: TrainSettings, split_seed: int) -> np.ndarray:
    """Split name of every row. Customers are the unit: the test part is fixed by ``test_seed``; the development
    customers are split by ``split_seed`` into train, validation_model and validation_selection."""
    customers = np.sort(frame[CUSTOMER_COLUMN].unique())
    order = np.random.default_rng(settings.test_seed).permutation(customers.shape[0])
    test_count = round(settings.test_share * customers.shape[0])
    test = set(customers[order[:test_count]].tolist())
    development = np.array([customer for customer in customers if customer not in test])
    order = np.random.default_rng(split_seed).permutation(development.shape[0])
    validation_count = round(settings.validation_share * development.shape[0])
    selection_count = round(settings.validation_selection_share * validation_count)
    assigned = {customer: SPLIT_TEST for customer in test}
    for position, index in enumerate(order):
        if position < selection_count:
            name = SPLIT_VALIDATION_SELECTION
        elif position < validation_count:
            name = SPLIT_VALIDATION_MODEL
        else:
            name = SPLIT_TRAIN
        assigned[str(development[index])] = name
    return np.array([assigned[str(customer)] for customer in frame[CUSTOMER_COLUMN]])


def macro_f1(true_labels: np.ndarray, predicted: np.ndarray, labels: tuple[str, ...] = SEGMENT_LABELS) -> float:
    """Mean F1 over the named classes."""
    scores = []
    for label in labels:
        hit = np.sum((predicted == label) & (true_labels == label))
        false_alarm = np.sum((predicted == label) & (true_labels != label))
        miss = np.sum((predicted != label) & (true_labels == label))
        denominator = 2 * hit + false_alarm + miss
        scores.append(0.0 if denominator == 0 else 2 * hit / denominator)
    return float(np.mean(scores))


def predicted_segments(uplift: np.ndarray, p_control: np.ndarray, rules: dict[str, float]) -> np.ndarray:
    return np.array([served_segment(float(u), float(p), rules) for u, p in zip(uplift, p_control, strict=True)])


def choose_segment_rules(
    uplift: np.ndarray,
    p_control: np.ndarray,
    true_labels: np.ndarray,
    grids: dict[str, tuple[float, ...]],
    precision_floor: float,
) -> tuple[dict[str, float], dict[str, Any]]:
    """Best validation-selection grid point under a do-not-disturb precision floor.

    The switched-off label is tried first. A do-not-disturb threshold is a candidate only when the rows have true
    do-not-disturb customers, and it is chosen only when it improves the macro F1 and labels them at or above the floor.
    The first maximum in grid order wins, so the choice is deterministic.
    """
    has_true_dnd = bool(np.any(true_labels == DND))
    candidates = [(DND_DISABLED_THRESHOLD, True)]
    if has_true_dnd:
        candidates += [(value, False) for value in grids["do_not_disturb_uplift_below"]]
    best_rules: dict[str, float] | None = None
    best_score = -1.0
    best_diagnostics: dict[str, Any] = {}
    for dnd, disabled in candidates:
        for persuadable, sure in product(grids["persuadable_uplift_at_least"], grids["sure_thing_control_rate_at_least"]):
            rules = {
                "do_not_disturb_uplift_below": dnd,
                "persuadable_uplift_at_least": persuadable,
                "sure_thing_control_rate_at_least": sure,
            }
            predicted = predicted_segments(uplift, p_control, rules)
            dnd_mask = predicted == DND
            predicted_dnd = int(dnd_mask.sum())
            precision = float(np.mean(true_labels[dnd_mask] == DND)) if predicted_dnd else None
            if not disabled and predicted_dnd and (precision or 0.0) < precision_floor:
                continue
            score = macro_f1(true_labels, predicted)
            if score > best_score:
                best_rules, best_score = rules, score
                best_diagnostics = {
                    "macro_f1": score,
                    "do_not_disturb_enabled": not disabled,
                    "do_not_disturb_precision": precision,
                    "do_not_disturb_rows": predicted_dnd,
                    "true_do_not_disturb_rows": int(np.sum(true_labels == DND)),
                }
    if best_rules is None:
        raise ValueError("selection grids are empty")
    return best_rules, best_diagnostics


def _plain(value: Any) -> Any:
    if isinstance(value, dict):
        return {key: _plain(item) for key, item in value.items()}
    if isinstance(value, (list, tuple)):
        return [_plain(item) for item in value]
    if isinstance(value, (np.floating, float)):
        return None if not np.isfinite(value) else round(float(value), 10)
    if isinstance(value, (np.integer, int)) and not isinstance(value, bool):
        return int(value)
    return value


def confusion(true_labels: np.ndarray, predicted: np.ndarray) -> dict[str, dict[str, int]]:
    return {
        truth: {label: int(np.sum((true_labels == truth) & (predicted == label))) for label in SEGMENT_LABELS}
        for truth in SEGMENT_LABELS
    }


def segment_precision(true_labels: np.ndarray, predicted: np.ndarray, label: str) -> dict[str, Any]:
    mask = predicted == label
    rows = int(mask.sum())
    return {"rows": rows, "precision": float(np.mean(true_labels[mask] == label)) if rows else None}


def fit_and_select(
    settings: TrainSettings, spec: LearnerSpec, frame: pd.DataFrame, splits: np.ndarray, true_labels: np.ndarray
) -> FittedLearner:
    """Fit one learner spec on train rows, then choose its thresholds on validation_selection. No test rows are read."""
    model, rounds = fit_learner(
        spec, frame.loc[splits == SPLIT_TRAIN], frame.loc[splits == SPLIT_VALIDATION_MODEL], product_booster(settings)
    )
    selected = splits == SPLIT_VALIDATION_SELECTION
    _, p_control = predict_arms(model, frame.loc[selected])
    uplift = learner_scores(model, frame.loc[selected])
    rules, selection = choose_segment_rules(
        uplift, p_control, true_labels[selected], settings.grids, settings.dnd_precision_floor
    )
    print(f"{CHECK_PREFIX} {spec.id} validation thresholds={rules} diagnostics={selection}", flush=True)
    return FittedLearner(spec=spec, model=model, rounds=rounds, rules=rules, selection=selection)


def _reference_metrics(prepared_rows: Any, settings: TrainSettings) -> dict[str, dict[str, float]]:
    """Metrics of the perfect score (rank by the true effect) and of a random ranking on the same test rows.

    The random ranking shuffles the model's own predictions across the rows, so it keeps their scale and only loses the
    link to the rows: ranking metrics fall to chance and PEHE shows the cost of the same values on the wrong contacts.
    """
    from dataclasses import replace  # noqa: PLC0415

    top_share, grid = settings.benchmark.top_share, settings.benchmark.grid_points
    perfect = PreparedScores(replace(prepared_rows, score=prepared_rows.tau), top_share, grid).metrics()
    rng = np.random.default_rng(settings.random_reference_seed)
    draws = [
        PreparedScores(replace(prepared_rows, score=rng.permutation(prepared_rows.score)), top_share, grid).metrics()
        for _ in range(settings.random_reference_draws)
    ]
    random_mean = {key: float(np.nanmean([draw[key] for draw in draws])) for key in METRIC_KEYS}
    return {"perfect": perfect, "random_mean": random_mean}


def evaluate_test(
    settings: TrainSettings, fitted: FittedLearner, test_frame: pd.DataFrame, propensity: float
) -> dict[str, Any]:
    """Contract metrics, curves and deciles of the test split. Only called after every choice is frozen."""
    bench = settings.benchmark
    labels = bench.generator.labels
    uplift = learner_scores(fitted.model, test_frame)
    p_treated, p_control = predict_arms(fitted.model, test_frame)
    rows = scored_rows(test_frame, uplift, p_treated, p_control, propensity, labels.persuadable_tau_at_least)
    prepared = PreparedScores(rows, bench.top_share, bench.grid_points)
    unique, index = np.unique(test_frame[CUSTOMER_COLUMN].to_numpy(), return_inverse=True)
    weights = customer_weights(index, unique.shape[0], settings.bootstrap_replicates, settings.bootstrap_seed)
    point = prepared.metrics()
    metric_draws = bootstrap_metrics(prepared, weights)
    metrics = []
    for key in METRIC_KEYS:
        low, high = percentile_interval(metric_draws[key])
        metrics.append({"key": key, "value": point[key], "ci_low": low, "ci_high": high})
    decile_point = prepared.decile_table()
    decile_draws = bootstrap_deciles(prepared, weights)
    counts = prepared.decile_counts()
    deciles = []
    for position in range(DECILES):
        low, high = percentile_interval(decile_draws["observed"][:, position])
        deciles.append(
            {
                "decile": position + 1,
                "rows": int(counts[position]),
                "predicted_uplift": float(decile_point["predicted"][position]),
                "true_uplift": float(decile_point["true"][position]),
                "observed_uplift": float(decile_point["observed"][position]),
                "ci_low": low,
                "ci_high": high,
            }
        )
    return {
        "rows": rows,
        "prepared": prepared,
        "metrics": metrics,
        "curves": prepared.curves(),
        "deciles": deciles,
        "p_control": p_control,
        "uplift": uplift,
        "references": _reference_metrics(rows, settings),
    }


def evaluation_payload(version: str, fitted: FittedLearner, evaluation: dict[str, Any], row_count: int) -> dict[str, Any]:
    """The ``evaluation.json`` body of the evaluation contract."""
    return _plain(
        {
            "model_version": version,
            "learner": fitted.name,
            "split": SPLIT_TEST,
            "rows": row_count,
            "data_kind": DATA_KIND,
            "scenario": PRODUCT_SCENARIO,
            "metrics": evaluation["metrics"],
            "curves": {name: {"points": points} for name, points in evaluation["curves"].items()},
            "deciles": evaluation["deciles"],
        }
    )


def model_version(settings: TrainSettings, fitted: FittedLearner, export_manifest_sha: str) -> str:
    identity = {
        "config_sha256": settings.config_sha256,
        "demo_export_manifest_sha256": export_manifest_sha,
        "learner": fitted.name,
        "rounds": fitted.rounds,
        "segment_rules": fitted.rules,
    }
    digest = hashlib.sha256(json.dumps(identity, sort_keys=True).encode("utf-8")).hexdigest()[:HASH_CHARS]
    return f"{MODEL_NAME}-{settings.trained_at:%Y%m%d}-{digest}"


def write_artifact(
    settings: TrainSettings,
    fitted: FittedLearner,
    version: str,
    evaluation: dict[str, Any],
    scenario: Scenario,
    base_metadata: dict[str, Any],
    split_counts: dict[str, int],
    export_manifest_sha: str,
) -> Path:
    directory = settings.artifact_root / version
    directory.mkdir(parents=True, exist_ok=True)
    files: dict[str, str] = {}
    for key, booster in fitted.model.models.items():
        model_path = directory / BOOSTER_FILE_BY_KEY[key]
        # Early stopping keeps the best iteration; slicing drops the rounds after it so the service scores the same model.
        booster.booster[: booster.rounds].save_model(model_path)
        files[BOOSTER_FILE_BY_KEY[key]] = sha256_file(model_path)
    if fitted.spec.calibrated:
        tables = fitted.model.tables  # type: ignore[attr-defined]  # only a calibrated learner has tables
        write_json(directory / UPLIFT_CALIBRATION_FILE, {arm: table.to_json() for arm, table in tables.items()})
        files[UPLIFT_CALIBRATION_FILE] = sha256_file(directory / UPLIFT_CALIBRATION_FILE)
    expected = set(UPLIFT_LEARNER_FILES[fitted.name])
    if set(files) - {EVALUATION_FILE} != expected:
        raise RuntimeError(f"learner {fitted.name} wrote {sorted(files)}, expected {sorted(expected)}")

    payload = evaluation_payload(version, fitted, evaluation, len(evaluation["rows"].score))
    write_json(directory / EVALUATION_FILE, payload)
    files[EVALUATION_FILE] = sha256_file(directory / EVALUATION_FILE)

    effect = scenario.effect
    manifest: dict[str, Any] = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "model_name": MODEL_NAME,
        "version": version,
        "kind": "uplift",
        "feature_schema_version": 1,
        "provenance": PROVENANCE,
        "trained_at": settings.trained_at.isoformat(),
        "label": LABEL,
        # The served name is the spec id: a calibrated and an uncalibrated model never share one.
        "learner": fitted.name,
        "learner_family": fitted.spec.learner,
        "calibration": fitted.spec.calibration,
        "feature_order": list(FEATURE_FIELDS),
        "segment_rules": fitted.rules,
        "metrics": {
            "label": LABEL,
            "evaluation_split": SPLIT_TEST,
            "scenario": PRODUCT_SCENARIO,
            "test": {item["key"]: {k: item[k] for k in ("value", "ci_low", "ci_high")} for item in payload["metrics"]},
        },
        "files": files,
        "training_data": {
            "source": "Online Retail II demo export (cleaned orders)",
            "demo_export_manifest_sha256": export_manifest_sha,
            "scenario": PRODUCT_SCENARIO,
            "cell": scenario.cell.cell_id,
            "snapshots": base_metadata["snapshots"],
            "outcome_window_days": base_metadata["outcome_window_days"],
            "effect": "simulated: logit-scale effect of the product scenario in configs/crm_uplift_generator.yaml; "
            "the real baseline outcome is kept and the treated outcome is coupled to it",
            "true_effect": "tau(x) = p1(x) - p0(x), p0 an out-of-fold model of the real outcome",
            "family": scenario.cell.family,
            "target_ate": effect["target_ate"],
            "achieved": effect["achieved"],
            "baseline": {
                key: base_metadata["baseline"][key]
                for key in ("auc", "log_loss", "brier", "expected_calibration_error", "prevalence")
            },
            "standardization": base_metadata["standardization"],
            "control_share": scenario.cell.control_share,
            "rows": effect["rows"],
            "customers": effect["customers"],
            "splits": split_counts,
            "outcome_seed": settings.outcome_seed,
            "config_sha256": settings.config_sha256,
        },
        "rounds": fitted.rounds,
        "seed": settings.model_seed,
    }
    treated_share = getattr(fitted.model, "treated_share", None)
    if treated_share is not None:
        # The constant propensity of the X and DR uplift (randomized assignment); the ensemble takes it from its X member.
        manifest["treated_share"] = treated_share
    if fitted.spec.learner == UPLIFT_LEARNER_ENSEMBLE:
        # The member components of the ensemble, each with its own files in this directory (see UPLIFT_LEARNER_FILES).
        manifest["members"] = [member.family for member in fitted.model.members]
    write_json(directory / MANIFEST_FILE, _plain(manifest))
    return directory


def _metric_cell(item: dict[str, Any]) -> str:
    def fmt(value: float | None) -> str:
        return "n/a" if value is None else f"{value:.4f}"

    return f"{fmt(item['value'])} [{fmt(item['ci_low'])}, {fmt(item['ci_high'])}]"


def render_report(
    settings: TrainSettings,
    fitted: FittedLearner,
    version: str,
    scenario: Scenario,
    base_metadata: dict[str, Any],
    split_counts: dict[str, int],
    evaluation: dict[str, Any],
    table: dict[str, dict[str, int]],
    dnd: dict[str, Any],
    per_segment_effect: dict[str, float | None],
    macro_f1_served: float,
) -> str:
    name = fitted.name
    rules, selection = fitted.rules, fitted.selection
    bench = settings.benchmark
    share = f"{bench.top_share:.0%}"
    effect = scenario.effect
    achieved = effect["achieved"]
    baseline = base_metadata["baseline"]
    references = evaluation["references"]
    try:
        access_path = settings.test_access_path(name).relative_to(ML_ROOT).as_posix()
    except ValueError:
        access_path = settings.test_access_path(name).name
    if selection["do_not_disturb_enabled"]:
        dnd_text = f"enabled at {rules['do_not_disturb_uplift_below']:g}"
    elif selection["true_do_not_disturb_rows"] == 0:
        dnd_text = "switched off: the validation rows have no true do-not-disturb customers"
    else:
        dnd_text = "switched off: no threshold both met the precision floor and improved the macro F1"
    validation_precision = selection.get("do_not_disturb_precision")
    lines = [
        f"# CRM uplift demo ({name}): pipeline validation on semi-synthetic data, not an effect estimate",
        "",
        f"> {LABEL}. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated "
        f"by the generator in `configs/crm_uplift_generator.yaml` (scenario `{PRODUCT_SCENARIO}`). The numbers show how well "
        "the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect "
        "of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its "
        "ranking.",
        "",
        "## Setup",
        "",
        f"- Artifact: `{version}` (provenance `{PROVENANCE}`, learner `{name}`, scenario `{PRODUCT_SCENARIO}`). It is a "
        "candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.",
        SERVED_DEFAULT_NOTE,
        f"- Scenario `{scenario.cell.cell_id}`: family `{scenario.cell.family}`, target ATE {effect['target_ate']:g}, "
        f"heterogeneity (std of the true effect / ATE) {effect['target_heterogeneity']:g}, control share "
        f"{scenario.cell.control_share:g}, all customers. Achieved on these rows: ATE {achieved['ate']:.4f}, std of the true "
        f"effect {achieved['tau_std']:.4f}, true effect from {achieved['tau_min']:.3f} to {achieved['tau_max']:.3f}, "
        f"{achieved['negative_share']:.1%} of rows with a negative effect.",
        f"- Panel: {effect['rows']} rows of {effect['customers']} customers, monthly snapshots "
        f"{base_metadata['snapshots'][0][:10]} to {base_metadata['snapshots'][-1][:10]}. Outcome: a real purchase within "
        f"{base_metadata['outcome_window_days']} days (baseline rate {base_metadata['baseline_rate']:.4f}), the treated "
        "outcome is simulated and coupled to it.",
        f"- Baseline model p0 (generator component, out-of-fold by customer): AUC {baseline['auc']:.4f}, log loss "
        f"{baseline['log_loss']:.4f} (prevalence only {baseline['log_loss_prevalence']:.4f}), expected calibration error "
        f"{baseline['expected_calibration_error']:.4f}.",
        f"- Splits (rows; customers never cross a split): {split_counts}. `validation_model` stops the boosters; "
        "`validation_selection` chooses the segment thresholds; the test customers are fixed once.",
        f"- Learner `{name}`: {_learner_text(fitted)}; rounds kept {fitted.rounds}, early stopping on `validation_model` "
        "(logloss for the classifiers, rmse for the X and DR regressors); "
        + (
            "tuned overrides of the shared booster settings of the benchmark config."
            if fitted.spec.tuned
            else "the shared booster settings of the benchmark config."
        ),
        "- Thresholds chosen on `validation_selection` only: "
        + ", ".join(f"{key} = {value:g}" for key, value in rules.items())
        + f" (validation macro F1 {selection['macro_f1']:.4f}; do-not-disturb {dnd_text}"
        + (
            f", validation precision {validation_precision:.2f} on {selection['do_not_disturb_rows']} rows"
            if validation_precision is not None
            else ""
        )
        + ").",
        "",
        f"## Test split (opened once per learner after every choice was frozen; top share {share})",
        "",
        "| Metric | Model [95 % interval] | Perfect score | Random mean |",
        "|---|---|---|---|",
    ]
    for item in evaluation["metrics"]:
        key = item["key"]
        label = REPORT_METRIC_LABELS[key].format(share=share)
        lines.append(
            f"| {label} | {_metric_cell(item)} | {references['perfect'][key]:.4f} | {references['random_mean'][key]:.4f} |"
        )
    lines += [
        "",
        f"- Rows: {len(evaluation['rows'].score)}. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of "
        f"{settings.random_reference_draws} draws). A model value near the random mean is noise.",
        f"- Intervals: percentile intervals of {settings.bootstrap_replicates} customer-level Poisson bootstrap draws (all rows "
        "of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome "
        "draw; the benchmark report measures those.",
        "- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); "
        "the other keys use the known true effect.",
        "",
        "## Deciles (1 = highest predicted uplift)",
        "",
        "| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |",
        "|---|---|---|---|---|",
    ]
    for decile in evaluation["deciles"]:
        observed = (
            "n/a"
            if decile["observed_uplift"] is None or not np.isfinite(decile["observed_uplift"])
            else f"{decile['observed_uplift']:+.4f} [{_signed(decile['ci_low'])}, {_signed(decile['ci_high'])}]"
        )
        lines.append(
            f"| {decile['decile']} | {decile['rows']} | {decile['predicted_uplift']:+.4f} | {decile['true_uplift']:+.4f} | {observed} |"
        )
    lines += [
        "",
        "## Segment labels on test (frozen thresholds)",
        "",
        "True labels come from the true effect and baseline (`true_labels` in the generator config).",
        "",
        "| True segment | " + " | ".join(SEGMENT_LABELS) + " |",
        "|---|" + "---|" * len(SEGMENT_LABELS),
    ]
    for truth in SEGMENT_LABELS:
        counts = table[truth]
        lines.append(f"| {truth} | " + " | ".join(str(counts[label]) for label in SEGMENT_LABELS) + " |")
    lines += [
        "",
        f"- Macro F1 over the four labels: {macro_f1_served:.4f}.",
        "- Do-not-disturb precision on test: "
        + (
            f"{dnd['precision']:.2f} on {dnd['rows']} served rows."
            if dnd["precision"] is not None
            else "no served rows, the label is switched off or never fires."
        ),
        "- Mean true effect of the customers served in each segment (test): "
        + ", ".join(
            f"{label} {value:.4f}" if value is not None else f"{label} none" for label, value in per_segment_effect.items()
        )
        + ".",
        "",
        "## Limits",
        "",
        "- The effect is simulated by construction. A high ranking metric shows the model recovers that effect, not that an "
        "email changes behaviour.",
        "- No accuracy is claimed: an individual treatment effect is never observed, so accuracy does not apply.",
        "- Baseline outcomes are one purchase in 30 days from Online Retail II (UK, 2009-2011), not a marketing exposure log.",
        "- The segment thresholds used the true labels on validation, so the segment scores are optimistic about the served "
        "rule. The test split was not used for any choice.",
        "- The demo model must not drive hard exclusion in the product: its do_not_disturb label is advisory.",
        "- Only the demo population: customers with a purchase history. New customers are not covered.",
        "",
        "## Reproduce",
        "",
        "```bash",
        "uv run --directory ml --group train python -m parley_ml.uplift.train_crm_demo --config configs/crm_uplift_demo.yaml",
        "```",
        "",
        "A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access "
        f"log at `{access_path}`. Changed configs are refused, so the test split cannot be reused while the procedure is "
        "being tuned.",
        "",
    ]
    return "\n".join(lines)


def _signed(value: float | None) -> str:
    return "n/a" if value is None else f"{value:+.4f}"


def _learner_text(fitted: FittedLearner) -> str:
    text = LEARNER_DESCRIPTIONS[fitted.spec.learner]
    if fitted.spec.calibrated:
        text += f"; {CALIBRATION_DESCRIPTIONS[fitted.spec.calibration]}"
    if fitted.spec.tuned:
        text += "; tuned hyperparameters of the frozen tuned-parameters file"
    return text


def run(config_path: Path, root: Path = ML_ROOT, reproduce: bool = False) -> dict[str, dict[str, Any]]:
    """Train every learner of the config. Returns one result per learner name."""
    settings = load_train_settings(config_path, root)
    refuse_stub_in_artifact_root(settings.artifact_root)
    bench = settings.benchmark
    generator = bench.generator
    base = load_or_build_base(generator)
    scenario = build_scenario(base, generator, generator.product)
    frame = with_outcomes(scenario, settings.outcome_seed)
    splits = assign_splits(frame, settings, settings.split_seed)
    true_labels = true_segments(
        frame[TAU_COLUMN].to_numpy(dtype=float), frame[P0_COLUMN].to_numpy(dtype=float), generator.labels
    )
    split_counts = {name: int(np.sum(splits == name)) for name in SPLITS}
    propensity = 1.0 - generator.product.control_share
    export_manifest_sha = sha256_file(generator.export_dir / "manifest.json")
    print(f"{CHECK_PREFIX} rows={len(frame)} splits={split_counts} scenario={scenario.cell.cell_id}", flush=True)

    # Every learner is fit and its thresholds frozen before any test split is opened. Every access log is checked
    # before the first opening, so a refused log cannot leave one learner opened and another not.
    require_tuned(bench)
    specs = [bind_tuned(spec, bench.tuned_params) for spec in settings.specs]
    fitted = [fit_and_select(settings, spec, frame, splits, true_labels) for spec in specs]
    for item in fitted:
        check_access(settings.test_access_path(item.name), settings.config_sha256, reproduce)
    results: dict[str, dict[str, Any]] = {}
    test_mask = splits == SPLIT_TEST
    test_frame = frame.loc[test_mask]
    test_labels = true_labels[test_mask]
    for item in fitted:
        # The test split is opened only here, after every choice is frozen, and the attempt is recorded first.
        attempt = record_attempt(settings.test_access_path(item.name), settings.config_sha256, reproduce)
        evaluation = evaluate_test(settings, item, test_frame, propensity)
        served = predicted_segments(evaluation["uplift"], evaluation["p_control"], item.rules)
        tau = test_frame[TAU_COLUMN].to_numpy(dtype=float)
        per_segment_effect = {
            label: float(tau[served == label].mean()) if np.any(served == label) else None for label in SEGMENT_LABELS
        }
        version = model_version(settings, item, export_manifest_sha)
        directory = write_artifact(
            settings, item, version, evaluation, scenario, base.metadata, split_counts, export_manifest_sha
        )
        report = render_report(
            settings,
            item,
            version,
            scenario,
            base.metadata,
            split_counts,
            evaluation,
            confusion(test_labels, served),
            segment_precision(test_labels, served, DND),
            per_segment_effect,
            macro_f1(test_labels, served),
        )
        results_md = settings.results_md_path(item.name)
        results_md.parent.mkdir(parents=True, exist_ok=True)
        results_md.write_text(report, encoding="utf-8", newline="\n")
        update_attempt(settings.test_access_path(item.name), attempt, {"version": version, "outcome": "completed"})
        print(f"{CHECK_PREFIX} {item.name} artifact {directory.name}", flush=True)
        results[item.name] = {
            "learner": item.name,
            "version": version,
            "artifact": directory,
            "rules": item.rules,
            "metrics": {metric["key"]: metric for metric in evaluation["metrics"]},
            "split_counts": split_counts,
        }
    return results


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Train the semi-synthetic crm_uplift product model, one artifact per learner.")
    parser.add_argument("--config", required=True, type=Path, help="Path to crm_uplift_demo.yaml")
    parser.add_argument(
        "--reproduce",
        action="store_true",
        help="Allowed only after the same configs already opened the test split; used for the determinism check.",
    )
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    results = run(config, reproduce=args.reproduce)
    for name, result in results.items():
        print(f"{CHECK_PREFIX} done learner={name} version={result['version']}", flush=True)


if __name__ == "__main__":
    main()
