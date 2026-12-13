"""RQ1 protocol on Criteo: cross-validated selection metrics, the first test opening under this procedure, the timing measurement and the commands.

Commands (run from ml/; every phase resumes from the files it already wrote):
    uv run --directory ml --group train python -m parley_ml.uplift.rq1_protocol measure --config configs/rq1_protocol.yaml
    uv run --directory ml --group train python -m parley_ml.uplift.rq1_protocol cv --config configs/rq1_protocol.yaml
    uv run --directory ml --group train python -m parley_ml.uplift.rq1_protocol final --config configs/rq1_protocol.yaml --reason "..."
    uv run --directory ml python -m parley_ml.uplift.rq1_protocol render --config configs/rq1_protocol.yaml

``measure`` fits each learner once at the CV fold size on training rows only; it opens no test split and writes no access log.
``cv`` never touches the test split. ``final`` refits on train + validation, then opens the test split (one recorded opening under this procedure; access log, with
``--reason``) and scores it. ``render`` rebuilds the report from stored results and never opens anything.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import time
import traceback
from collections.abc import Mapping
from pathlib import Path
from typing import Any, Final

import numpy as np

from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.rq1_config import (
    PROCEDURE_FILE,
    Rq1Protocol,
    bind_directory,
    load_protocol,
    load_tuned_params,
    load_tuning,
    procedure_sha256,
    read_tuned_config_sha256,
    tuning_sha256,
)
from parley_ml.uplift.rq1_data import TEST, TRAIN, VALIDATION, Rq1Rows, concatenate, outcome_strata, read_rows, stratified_folds, stratified_holdout
from parley_ml.uplift.rq1_learners import (
    capped_boosters,
    ensemble_triple,
    fit_learner,
    is_saved,
    load_learner,
    predict_triple,
    rounds_of,
    save_learner,
)
from parley_ml.uplift.rq1_metrics import PredictionSet, ScoredSet, evaluate_learners
from parley_ml.uplift.test_access import AccessLogError, append_attempt, read_access, update_attempt

LOG_PREFIX: Final = "[rq1 protocol]"
FOLDS_FILE: Final = "folds.npy"
METRICS_FILE: Final = "metrics.json"
TEST_DIR: Final = "test"
MODELS_DIR: Final = "models"
MEASURE_NOTE: Final = "measured on training rows only, full early stopping at max_rounds; no test split, no access log"
COMPLETED: Final = "completed"
PURPOSE_FINAL: Final = "final"
# Booster counts per learner, used to split a learner's measured time between its components (configs: learners).
X_BOOSTERS: Final = 4  # outcome arms (2) and effect regressors (2)
X_ARM_BOOSTERS: Final = 2
DR_ARM_BOOSTERS: Final = 2  # arm models of the DR outcome component; cross-fitting adds 2 per internal fold


def log(protocol: Rq1Protocol, message: str) -> None:
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')} {LOG_PREFIX} {message}"
    print(line, flush=True)
    protocol.log_path.parent.mkdir(parents=True, exist_ok=True)
    with protocol.log_path.open("a", encoding="utf-8", newline="\n") as handle:
        handle.write(line + "\n")


# ---------------------------------------------------------------------------------------------------------------------
# Files: atomic writes, procedure hash, folds, units
# ---------------------------------------------------------------------------------------------------------------------


def _atomic_npz(path: Path, **arrays: np.ndarray) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    with temporary.open("wb") as handle:
        np.savez(handle, **arrays)
    os.replace(temporary, path)


def _atomic_json(path: Path, payload: Mapping[str, Any]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(dict(payload), indent=2, sort_keys=False) + "\n", encoding="utf-8", newline="\n")
    os.replace(temporary, path)


def _atomic_npy(path: Path, array: np.ndarray) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    with temporary.open("wb") as handle:
        np.save(handle, array)
    os.replace(temporary, path)


def require_tuned(protocol: Rq1Protocol) -> str:
    """The procedure hash, after checking that the frozen tuned file belongs to the current protocol and tuning configs."""
    if not protocol.tuned_path.exists():
        raise FileNotFoundError(f"{protocol.tuned_path} is missing; run parley_ml.uplift.rq1_tuning first (the file is frozen before any CV fit)")
    recorded = read_tuned_config_sha256(protocol.tuned_path)
    current = tuning_sha256(protocol)
    if recorded != current:
        raise ValueError(
            f"{protocol.tuned_path} was tuned under another protocol or tuning config (config_sha256 {recorded[:12]}, current "
            f"configs {current[:12]}); neither config may be edited after tuning, so the tuned file cannot be reused"
        )
    return procedure_sha256(protocol)


def check_procedure(directory: Path, procedure: str) -> None:
    """Every artifact directory belongs to one config hash and to the code that started it (see ``bind_directory``)."""
    bind_directory(directory, "procedure", procedure)


def load_or_build_folds(directory: Path, strata: np.ndarray, folds: int, seed: int) -> np.ndarray:
    path = directory / FOLDS_FILE
    if path.exists():
        return np.load(path)
    assignment = stratified_folds(strata, folds, seed)
    _atomic_npy(path, assignment)
    return assignment


def unit_paths(fold_dir: Path, name: str) -> tuple[Path, Path]:
    return fold_dir / f"{name}.npz", fold_dir / f"{name}.json"


def unit_done(fold_dir: Path, name: str) -> bool:
    return unit_paths(fold_dir, name)[1].exists()


def save_unit(fold_dir: Path, name: str, triple: tuple[np.ndarray, np.ndarray, np.ndarray], meta: Mapping[str, Any]) -> None:
    """Held-out predictions (float32, the precision the boosters produce) first, then the meta file that marks the unit done."""
    npz_path, json_path = unit_paths(fold_dir, name)
    score, treated, control = triple
    _atomic_npz(npz_path, score=score.astype(np.float32), treated=treated.astype(np.float32), control=control.astype(np.float32))
    _atomic_json(json_path, meta)


def load_unit(fold_dir: Path, name: str) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    with np.load(unit_paths(fold_dir, name)[0]) as data:
        return (
            data["score"].astype(np.float64),
            data["treated"].astype(np.float64),
            data["control"].astype(np.float64),
        )


# ---------------------------------------------------------------------------------------------------------------------
# Cross-validation (selection metrics; no test split)
# ---------------------------------------------------------------------------------------------------------------------


def cv_repeat_seed(protocol: Rq1Protocol, repeat: int) -> int:
    return protocol.cv_split_seed + repeat * protocol.cv_repeat_stride


def run_cv(protocol: Rq1Protocol, universe: Rq1Rows | None = None) -> None:
    """Out-of-fold predictions and per-repeat metrics for every outcome, repeat, fold and learner. Resumable per unit."""
    procedure = require_tuned(protocol)
    tuned = load_tuned_params(protocol.tuned_path)
    protocol.cv_dir.mkdir(parents=True, exist_ok=True)
    check_procedure(protocol.cv_dir, procedure)
    if universe is None:
        rows = read_rows(protocol, (TRAIN, VALIDATION))
        universe = concatenate([rows[TRAIN], rows[VALIDATION]])
        del rows
    propensity = universe.treated_share()
    log(protocol, f"cv procedure={procedure[:12]} rows={universe.rows} propensity={propensity:.6f} folds={protocol.cv_folds} repeats={protocol.cv_repeats}")
    for outcome in protocol.outcomes:
        strata = outcome_strata(universe.treatment, universe.labels[outcome])
        for repeat in range(protocol.cv_repeats):
            repeat_dir = protocol.cv_dir / outcome / f"repeat_{repeat}"
            folds = load_or_build_folds(repeat_dir, strata, protocol.cv_folds, cv_repeat_seed(protocol, repeat))
            for fold in range(protocol.cv_folds):
                fold_dir = repeat_dir / f"fold_{fold}"
                pending = [name for name in protocol.fitted if not unit_done(fold_dir, name)]
                if pending:
                    _run_fold(protocol, universe, tuned[outcome], outcome, strata, folds, repeat, fold, fold_dir, pending, propensity)
            if not (repeat_dir / METRICS_FILE).exists():
                _repeat_metrics(protocol, universe, outcome, repeat, repeat_dir, folds, propensity, procedure)
                log(protocol, f"metrics {outcome} repeat {repeat} written")


def _run_fold(
    protocol: Rq1Protocol,
    universe: Rq1Rows,
    overrides: Mapping[str, Mapping[str, Any]],
    outcome: str,
    strata: np.ndarray,
    folds: np.ndarray,
    repeat: int,
    fold: int,
    fold_dir: Path,
    pending: list[str],
    propensity: float,
) -> None:
    seed_base = cv_repeat_seed(protocol, repeat)
    fit_index = np.flatnonzero(folds != fold)
    held_index = np.flatnonzero(folds == fold)
    stop_mask = stratified_holdout(strata[fit_index], protocol.cv_stop_share, seed=seed_base + 1 + fold)
    train = universe.subset(fit_index[~stop_mask]).as_split(TRAIN, outcome)
    stop = universe.subset(fit_index[stop_mask]).as_split(VALIDATION, outcome)
    held = universe.subset(held_index).features
    for name in pending:
        started = time.perf_counter()
        learner = fit_learner(name, overrides, protocol, train, stop, outcome, seed=protocol.cv_model_seed + repeat * protocol.cv_repeat_stride)
        seconds = time.perf_counter() - started
        triple = predict_triple(learner, held)
        capped = capped_boosters(learner)
        save_unit(
            fold_dir,
            name,
            triple,
            {
                "learner": name,
                "outcome": outcome,
                "repeat": repeat,
                "fold": fold,
                "rounds": rounds_of(learner),
                "hit_max_rounds": bool(capped),
                "capped_boosters": capped,
                "fit_rows": int(train.rows),
                "stop_rows": int(stop.rows),
                "held_rows": int(held.shape[0]),
                "seconds": round(seconds, 2),
                "propensity": propensity,
            },
        )
        log(protocol, f"unit {outcome} repeat {repeat} fold {fold} {name} seconds={seconds:.0f} rounds={rounds_of(learner)}")
        if capped:
            log(protocol, f"WARNING unit {outcome} repeat {repeat} fold {fold} {name}: booster(s) {capped} reached max_rounds={protocol.max_rounds}")
        del learner, triple
    del train, stop, held


def _repeat_metrics(
    protocol: Rq1Protocol,
    universe: Rq1Rows,
    outcome: str,
    repeat: int,
    repeat_dir: Path,
    folds: np.ndarray,
    propensity: float,
    procedure: str,
) -> None:
    """Assemble the out-of-fold predictions of one repeat, add the ensemble, score every learner and bootstrap."""
    rows = folds.shape[0]
    out_of_fold = {name: tuple(np.empty(rows) for _ in range(3)) for name in protocol.fitted}
    for fold in range(protocol.cv_folds):
        held_index = np.flatnonzero(folds == fold)
        for name in protocol.fitted:
            triple = load_unit(repeat_dir / f"fold_{fold}", name)
            for index, values in enumerate(triple):
                out_of_fold[name][index][held_index] = values
    members = [out_of_fold[name] for name in protocol.ensemble_members]
    out_of_fold[protocol.ensemble_id] = ensemble_triple(members)
    results = evaluate_learners(
        protocol,
        out_of_fold,
        universe.treatment,
        universe.labels[outcome],
        propensity,
        replicates=protocol.bootstrap_replicates,
        seed=protocol.bootstrap_seed + repeat,
        workers=protocol.metric_workers,
    )
    _atomic_json(
        repeat_dir / METRICS_FILE,
        {
            "procedure_sha256": procedure,
            "outcome": outcome,
            "repeat": repeat,
            "rows": rows,
            "propensity": propensity,
            "points": {name: result.point for name, result in results.items()},
            "draws": {name: {key: value.tolist() for key, value in result.draws.items()} for name, result in results.items()},
            "deciles": {name: result.deciles for name, result in results.items()},
        },
    )


# ---------------------------------------------------------------------------------------------------------------------
# Final: refit, the first test opening under this procedure, scoring
# ---------------------------------------------------------------------------------------------------------------------


def final_model_dir(protocol: Rq1Protocol, outcome: str, name: str) -> Path:
    return protocol.final_dir / MODELS_DIR / outcome / name


def require_cv_complete(protocol: Rq1Protocol) -> None:
    missing = [
        f"{outcome}/repeat_{repeat}"
        for outcome in protocol.outcomes
        for repeat in range(protocol.cv_repeats)
        if not (protocol.cv_dir / outcome / f"repeat_{repeat}" / METRICS_FILE).exists()
    ]
    if missing:
        raise FileNotFoundError(f"the CV is incomplete ({missing}); run the cv command first, the final step needs the full selection record")


def check_test_access(path: Path, procedure: str) -> None:
    """Refuse a second completed opening under any procedure, and a second opening under another procedure while one is open."""
    opened = [attempt for attempt in read_access(path)["attempts"] if attempt.get("opened_test_split")]
    if any(attempt.get("outcome") == COMPLETED for attempt in opened):
        raise AccessLogError(f"the RQ1 test split was already scored under this protocol (access log {path}); a second completed opening is refused")
    if any(attempt.get("procedure_sha256") != procedure for attempt in opened):
        raise AccessLogError(f"an unfinished opening of the test split belongs to another procedure (access log {path})")


def open_test_access(path: Path, procedure: str, reason: str) -> int:
    if not reason.strip():
        raise AccessLogError("the final step needs a --reason for the access log")
    check_test_access(path, procedure)
    return append_attempt(
        path,
        {"mode": PURPOSE_FINAL, "purpose": PURPOSE_FINAL, "procedure_sha256": procedure, "opened_test_split": True},
        reason=reason,
    )


def run_final(protocol: Rq1Protocol, reason: str, universe: Rq1Rows | None = None, test: Rq1Rows | None = None) -> None:
    procedure = require_tuned(protocol)
    tuned = load_tuned_params(protocol.tuned_path)
    require_cv_complete(protocol)
    protocol.final_dir.mkdir(parents=True, exist_ok=True)
    check_procedure(protocol.final_dir, procedure)
    if universe is None:
        rows = read_rows(protocol, (TRAIN, VALIDATION))
        universe = concatenate([rows[TRAIN], rows[VALIDATION]])
        del rows
    propensity = universe.treated_share()
    for outcome in protocol.outcomes:
        strata = outcome_strata(universe.treatment, universe.labels[outcome])
        stop_mask = stratified_holdout(strata, protocol.final_stop_share, seed=protocol.final_split_seed)
        train = universe.subset(np.flatnonzero(~stop_mask)).as_split(TRAIN, outcome)
        stop = universe.subset(np.flatnonzero(stop_mask)).as_split(VALIDATION, outcome)
        for name in protocol.fitted:
            directory = final_model_dir(protocol, outcome, name)
            if is_saved(directory):
                continue
            started = time.perf_counter()
            learner = fit_learner(name, tuned[outcome], protocol, train, stop, outcome, seed=protocol.final_model_seed)
            log(protocol, f"refit {outcome} {name} seconds={time.perf_counter() - started:.0f} rounds={rounds_of(learner)}")
            capped = capped_boosters(learner)
            if capped:
                log(protocol, f"WARNING refit {outcome} {name}: booster(s) {capped} reached max_rounds={protocol.max_rounds}")
            save_learner(learner, directory)
            del learner
        del train, stop
    attempt = open_test_access(protocol.access_log, procedure, reason)
    log(protocol, f"test split opened (attempt {attempt}) under procedure {procedure[:12]}")
    if test is None:
        test = read_rows(protocol, (TEST,), allow_test=True)[TEST]
    for outcome in protocol.outcomes:
        result_path = protocol.final_dir / TEST_DIR / f"{outcome}.json"
        if result_path.exists():
            continue
        triples: dict[str, PredictionSet] = {}
        rounds: dict[str, dict[str, int]] = {}
        capped: dict[str, list[str]] = {}
        for name in protocol.fitted:
            directory = final_model_dir(protocol, outcome, name)
            learner = load_learner(name, tuned[outcome], protocol, directory)
            triples[name] = predict_triple(learner, test.features)
            rounds[name] = rounds_of(learner)
            capped[name] = capped_boosters(learner)
            del learner
        triples[protocol.ensemble_id] = ensemble_triple([triples[name] for name in protocol.ensemble_members])
        results = evaluate_learners(
            protocol,
            triples,
            test.treatment,
            test.labels[outcome],
            propensity,
            replicates=protocol.bootstrap_replicates,
            seed=protocol.bootstrap_seed,
            workers=protocol.metric_workers,
        )
        _atomic_json(
            result_path,
            {
                "procedure_sha256": procedure,
                "outcome": outcome,
                "rows": test.rows,
                "treated_rows": int(np.sum(test.treatment == 1)),
                "propensity": propensity,
                "rounds": rounds,
                "capped_boosters": capped,
                "points": {name: result.point for name, result in results.items()},
                "draws": {name: {key: value.tolist() for key, value in result.draws.items()} for name, result in results.items()},
                "deciles": {name: result.deciles for name, result in results.items()},
            },
        )
        log(protocol, f"test scored {outcome}")
    _complete_test_access(protocol.access_log, attempt)
    log(protocol, f"final complete; test attempt {attempt} completed")


def _complete_test_access(path: Path, attempt: int) -> None:
    update_attempt(path, attempt, {"outcome": COMPLETED})


# ---------------------------------------------------------------------------------------------------------------------
# Measurement: one fit per learner at the CV fold size, training rows only
# ---------------------------------------------------------------------------------------------------------------------


def gpu_memory_used_mib() -> float | None:
    """Memory in use on the first GPU, from nvidia-smi; None when it cannot be read."""
    flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)  # Windows: no console window for the child process
    try:
        completed = subprocess.run(
            ["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
            capture_output=True,
            text=True,
            check=True,
            creationflags=flags,
        )
    except (OSError, subprocess.CalledProcessError):
        return None
    return float(completed.stdout.strip().splitlines()[0])


def measure_sizes(protocol: Rq1Protocol) -> dict[str, int]:
    """Rows of one CV fold: fitting and early-stopping rows, from the manifest counts of train + validation."""
    manifest = json.loads(protocol.manifest.read_text(encoding="utf-8"))
    files = manifest["split"]["files"]
    universe_rows = int(files[TRAIN]["rows"]) + int(files[VALIDATION]["rows"])
    fit_share = (protocol.cv_folds - 1) / protocol.cv_folds
    stop_rows = round(universe_rows * fit_share * protocol.cv_stop_share)
    fit_rows = round(universe_rows * fit_share) - stop_rows
    return {"universe_rows": universe_rows, "fit_rows": fit_rows, "stop_rows": stop_rows}


def time_metric_set(protocol: Rq1Protocol, triple: PredictionSet, held: SplitArrays, outcome: str) -> dict[str, float]:
    """One ScoredSet build and one weighted values call (with its Poisson draw) on held-out predictions, as seconds per row."""
    score, treated, control = triple
    propensity = float(np.mean(held.treatment))
    started = time.perf_counter()
    scored = ScoredSet(protocol, score, held.treatment, held.outcome(outcome), treated, control, propensity)
    build = time.perf_counter() - started
    rng = np.random.default_rng(protocol.bootstrap_seed)
    started = time.perf_counter()
    weights = rng.poisson(1.0, held.rows).astype(np.float64)
    draw = time.perf_counter() - started
    started = time.perf_counter()
    scored.values(weights)
    values = time.perf_counter() - started
    rows = float(held.rows)
    return {
        "rows": held.rows,
        "build_seconds_per_row": build / rows,
        "draw_seconds_per_row": draw / rows,
        "values_seconds_per_row": values / rows,
    }


def run_measure(protocol: Rq1Protocol) -> dict[str, Any]:
    """Fits every fitted learner once at the CV fold size with full early stopping (the protocol max_rounds), times the held-out
    prediction per learner and one metric set on the same held-out rows, and writes the phase estimates. Training rows only:
    no test split, no access log."""
    sizes = measure_sizes(protocol)
    rows = read_rows(protocol, (TRAIN,))[TRAIN]
    outcome = protocol.primary_outcome
    needed = sizes["fit_rows"] + sizes["stop_rows"]
    if needed > rows.rows:
        raise ValueError("the training split is smaller than one CV fold; the measurement would not be at fold size")
    strata = outcome_strata(rows.treatment, rows.labels[outcome])
    sample_mask = stratified_holdout(strata, needed / rows.rows, seed=protocol.cv_split_seed)
    sample = np.flatnonzero(sample_mask)
    stop_mask = stratified_holdout(strata[sample], sizes["stop_rows"] / sample.shape[0], seed=protocol.cv_split_seed + 1)
    train = rows.subset(sample[~stop_mask]).as_split(TRAIN, outcome)
    stop = rows.subset(sample[stop_mask]).as_split(VALIDATION, outcome)
    log(protocol, f"measure fit_rows={train.rows} stop_rows={stop.rows} (fold size {sizes['fit_rows']} + {sizes['stop_rows']}), "
                  f"shared settings, max_rounds={protocol.max_rounds}")
    timings: dict[str, dict[str, Any]] = {}
    held_triple: PredictionSet | None = None
    for name in protocol.fitted:
        before = gpu_memory_used_mib()
        started = time.perf_counter()
        learner = fit_learner(name, {}, protocol, train, stop, outcome, seed=protocol.cv_model_seed)
        seconds = time.perf_counter() - started
        after = gpu_memory_used_mib()
        capped = capped_boosters(learner)
        started = time.perf_counter()
        held_triple = predict_triple(learner, stop.features)
        predict_seconds = time.perf_counter() - started
        timings[name] = {
            "seconds": round(seconds, 1),
            "rounds": rounds_of(learner),
            "boosters": len(learner.models),
            "hit_max_rounds": bool(capped),
            "capped_boosters": capped,
            "predict_seconds_per_row": predict_seconds / stop.rows,
            "gpu_mib_before": before,
            "gpu_mib_after": after,
        }
        log(protocol, f"measure {name} seconds={seconds:.1f} predict_seconds={predict_seconds:.1f} rounds={rounds_of(learner)}")
        if capped:
            log(protocol, f"WARNING measure {name}: booster(s) {capped} reached max_rounds={protocol.max_rounds}")
        del learner
    assert held_triple is not None
    metric = time_metric_set(protocol, held_triple, stop, outcome)
    log(protocol, f"measure metric set rows={metric['rows']} build_s_per_row={metric['build_seconds_per_row']:.3e} "
                  f"values_s_per_row={metric['values_seconds_per_row']:.3e}")
    tuning = load_tuning(protocol.tuning_path)
    estimates = _estimate_hours(
        protocol,
        timings,
        sizes,
        train_rows=train.rows,
        metric=metric,
        tuning_candidates=tuning.candidates,
        tuning_used_rows=(tuning.folds - len(tuning.criterion_folds)) * rows.rows // tuning.folds,
        universe_rows=sizes["universe_rows"],
        test_rows=int(json.loads(protocol.manifest.read_text(encoding="utf-8"))["split"]["files"][TEST]["rows"]),
    )
    capped_any = any(item["hit_max_rounds"] for item in timings.values())
    result = {
        "note": MEASURE_NOTE,
        "outcome": outcome,
        "max_rounds": protocol.max_rounds,
        "any_booster_hit_max_rounds": capped_any,
        "sizes": {"fit_rows": train.rows, "stop_rows": stop.rows, "fold_fit_rows": sizes["fit_rows"], "fold_stop_rows": sizes["stop_rows"]},
        "settings": "shared (tuned parameters are not yet frozen when measured)",
        "learners": timings,
        "metric_set": metric,
        "cv_unit_bytes_computed": cv_unit_bytes(protocol, sizes["universe_rows"]),
        "estimates_hours": estimates,
    }
    _atomic_json(protocol.measure_path, result)
    log(protocol, f"measure estimates_hours={json.dumps(estimates)}")
    return result


def cv_unit_bytes(protocol: Rq1Protocol, universe_rows: int) -> int:
    """Bytes of the CV unit files, computed (not measured): every row is held out once per repeat and outcome, and each
    learner stores three float32 values per held-out row (score, predicted arm 1, predicted arm 0)."""
    return universe_rows * 3 * 4 * len(protocol.fitted) * protocol.cv_repeats * len(protocol.outcomes)


def _estimate_hours(
    protocol: Rq1Protocol,
    timings: Mapping[str, Mapping[str, Any]],
    sizes: Mapping[str, int],
    train_rows: int,
    metric: Mapping[str, float],
    tuning_candidates: int,
    tuning_used_rows: int,
    universe_rows: int,
    test_rows: int,
) -> dict[str, float]:
    """Wall-time estimate per phase from the measured fits, predictions and metric set (all at real sizes, linear in rows).

    Tuning: every candidate of every component, per outcome, on the fit and early-stopping rows of the tuning split; the X and
    DR outcome components are costed as their arm boosters (2 of 4 X boosters, 2 of 13 DR boosters), the effect components as the
    full fit. CV: every fold of every repeat and outcome: fit, predict the held-out fold, then the metric set of every learner.
    Final: one refit per outcome on train + validation (the measured fit scaled by rows), prediction of the test rows, and the
    metric set of the test split. Metric sets run one learner per worker (``metric_workers``), so their wall time is the total
    divided by the worker count (exact when there are as many workers as learners).
    """
    seconds = {name: float(timings[name]["seconds"]) for name in protocol.fitted}
    fold_fit = sum(seconds.values())
    predict_per_row = sum(float(timings[name]["predict_seconds_per_row"]) for name in protocol.fitted)
    x = seconds.get("x_learner", 0.0)
    dr = seconds.get("dr_learner", 0.0)
    dr_total_boosters = DR_ARM_BOOSTERS + 2 * protocol.internal_folds + 1
    candidate_cost = (
        seconds.get("response", 0.0)
        + seconds.get("s_learner", 0.0)
        + seconds.get("t_learner", 0.0)
        + x * X_ARM_BOOSTERS / X_BOOSTERS  # x_outcome
        + dr * DR_ARM_BOOSTERS / dr_total_boosters  # dr_outcome
        + x  # x_effect
        + dr  # dr_effect
    )
    tuning_scale = tuning_used_rows / (sizes["fit_rows"] + sizes["stop_rows"])
    outcomes = len(protocol.outcomes)
    folds_total = outcomes * protocol.cv_repeats * protocol.cv_folds
    held_rows_per_fold = universe_rows / protocol.cv_folds
    refit_scale = universe_rows * (1.0 - protocol.final_stop_share) / train_rows
    replicates = protocol.bootstrap_replicates
    per_row_metric = metric["build_seconds_per_row"] + (replicates + 1) * metric["values_seconds_per_row"] + replicates * metric["draw_seconds_per_row"]
    learners = len(protocol.learners)
    seconds_by_phase = {
        "tuning": outcomes * tuning_candidates * candidate_cost * tuning_scale,
        "cv": folds_total * (fold_fit + predict_per_row * held_rows_per_fold),
        "cv_metrics": outcomes * protocol.cv_repeats * learners * universe_rows * per_row_metric / protocol.metric_workers,
        "final": outcomes * (fold_fit * refit_scale + predict_per_row * test_rows),
        "test_metrics": outcomes * learners * test_rows * per_row_metric / protocol.metric_workers,
    }
    hours = {key: round(value / 3600.0, 2) for key, value in seconds_by_phase.items()}
    hours["total"] = round(sum(seconds_by_phase.values()) / 3600.0, 2)
    return hours


# ---------------------------------------------------------------------------------------------------------------------
# Command line
# ---------------------------------------------------------------------------------------------------------------------


def _config_path(value: Path, root: Path) -> Path:
    return value if value.is_absolute() else root / value


def main(argv: list[str] | None = None, root: Path = ML_ROOT) -> None:
    parser = argparse.ArgumentParser(description="RQ1 protocol: measurement, cross-validation, final test scoring and report.")
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("measure", "cv", "render"):
        command = commands.add_parser(name)
        command.add_argument("--config", required=True, type=Path, help="Path to configs/rq1_protocol.yaml")
    final = commands.add_parser("final")
    final.add_argument("--config", required=True, type=Path, help="Path to configs/rq1_protocol.yaml")
    final.add_argument("--reason", required=True, help="Why the test split is opened now (recorded in the access log)")
    args = parser.parse_args(argv)
    protocol = load_protocol(_config_path(args.config, root), root=root)
    try:
        if args.command == "measure":
            run_measure(protocol)
        elif args.command == "cv":
            run_cv(protocol)
        elif args.command == "final":
            run_final(protocol, args.reason)
        elif args.command == "render":
            from parley_ml.uplift.rq1_report import render  # noqa: PLC0415 (the report reads this module's file layout)

            render(protocol)
    except BaseException as error:
        log(protocol, f"FAILED {args.command}: {type(error).__name__}: {error}")
        log(protocol, traceback.format_exc().rstrip())
        raise


if __name__ == "__main__":
    main()
