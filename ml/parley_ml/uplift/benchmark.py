"""Benchmark of uplift learners on the ``crm_uplift`` generator grid (semi-synthetic, true effect known).

For every scenario of the grid and for every repeat, all rows are predicted out of fold by customer-level K-fold
cross-fitting (``crm_protocol.cross_fit``); new split, outcome and booster seeds per repeat. Each learner's metrics are
computed on the pooled out-of-fold rows and averaged over repeats; intervals come from a customer-level Poisson
bootstrap whose weights are shared by all learners, so differences between learners are paired. Scenarios run in
parallel processes and each writes its own result file, so an interrupted run can resume with ``--reproduce``.

The procedure is pre-registered in ``configs/crm_uplift_benchmark.yaml`` and the generator config; the hash of both goes
through the test-access log.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.benchmark --config configs/crm_uplift_benchmark.yaml
"""

from __future__ import annotations

import argparse
import json
import multiprocessing
import time
from concurrent.futures import ProcessPoolExecutor, as_completed
from dataclasses import dataclass
from datetime import UTC, datetime
from pathlib import Path
from typing import Any, Final

import numpy as np
import yaml

from parley_ml.datasets.checksums import write_json
from parley_ml.evaluation.uplift_suite import (
    METRIC_KEYS,
    PreparedScores,
    bootstrap_metrics,
    customer_weights,
    percentile_interval,
)
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_generator import (
    Cell,
    GeneratorBase,
    GeneratorConfig,
    build_scenario,
    load_generator_config,
    load_or_build_base,
    scenario_name,
    with_outcomes,
)
from parley_ml.uplift.crm_panel import CUSTOMER_COLUMN
from parley_ml.uplift.crm_protocol import booster_settings, cross_fit, scored_rows
from parley_ml.uplift.learners import LearnerSpec, bind_tuned, learner_spec
from parley_ml.uplift.test_access import check_access, hash_files, record_attempt, update_attempt
from parley_ml.uplift.tuned_params import load_tuned_params

LOG_PREFIX: Final = "[crm_uplift benchmark]"
SCHEMA_VERSION: Final = 1
WORKER_START_METHOD: Final = "spawn"
TUNED_PARAMS_KEY: Final = "tuned_params"


@dataclass(frozen=True)
class BenchmarkSettings:
    root: Path
    config_path: Path
    generator_path: Path
    generator: GeneratorConfig
    learners: tuple[str, ...]  # ids of the specs, in config order
    specs: tuple[LearnerSpec, ...]  # bound to the tuned parameters when the file exists
    booster_params: dict[str, Any]
    regression: dict[str, Any] | None  # objective and metric of the regressors; None when the config has none
    tuned_path: Path | None  # frozen tuned parameters file, when the config names one
    tuned_params: dict[str, dict[str, Any]] | None  # None until the file exists
    early_stopping_rounds: int
    max_rounds: int
    folds: int
    repeats: int
    validation_share: float
    split_seed: int
    outcome_seed: int
    model_seed: int
    repeat_stride: int
    baseline_learner: str
    candidates: tuple[str, ...]
    primary_metrics: tuple[str, ...]
    alpha: float
    top_share: float
    grid_points: int
    bootstrap_replicates: int
    bootstrap_seed: int
    workers: int
    nthread: int
    scenarios_dir: Path
    results_md: Path
    results_csv: Path
    log_path: Path
    test_access: Path
    config_sha256: str


def load_benchmark_settings(config_path: Path, root: Path = ML_ROOT) -> BenchmarkSettings:
    raw = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    generator_path = root / str(raw["generator_config"])
    learners, protocol = raw["learners"], raw["protocol"]
    comparisons, evaluation = raw["comparisons"], raw["evaluation"]
    parallel, output = raw["parallel"], raw["output"]
    specs = tuple(learner_spec(item) for item in learners["names"])
    names = tuple(spec.id for spec in specs)
    if len(set(names)) != len(names):
        raise ValueError("learners.names must hold distinct learner ids")
    baseline = str(comparisons["baseline"])
    candidates = tuple(str(name) for name in comparisons["candidates"])
    if baseline not in names or any(name not in names for name in candidates) or baseline in candidates:
        raise ValueError("comparisons must name a baseline and candidates among learners.names, not the baseline itself")
    primary = tuple(str(name) for name in comparisons["metrics"])
    if any(name not in METRIC_KEYS for name in primary):
        raise ValueError(f"comparisons.metrics must come from {list(METRIC_KEYS)}")
    if str(comparisons["by"]) != "family":
        raise ValueError("comparisons.by supports 'family' only")
    tuned_path = root / str(raw[TUNED_PARAMS_KEY]) if raw.get(TUNED_PARAMS_KEY) else None
    tuned = load_tuned_params(tuned_path) if tuned_path is not None and tuned_path.exists() else None
    regression = learners.get("regression")
    hashed = [config_path, generator_path] + ([tuned_path] if tuned_path is not None and tuned_path.exists() else [])
    return BenchmarkSettings(
        root=root,
        config_path=config_path,
        generator_path=generator_path,
        generator=load_generator_config(generator_path, root),
        learners=names,
        # Tuned specs stay unbound until the frozen file exists; run() refuses to start without it.
        specs=tuple(bind_tuned(spec, tuned) if tuned is not None else spec for spec in specs),
        booster_params=dict(learners["xgboost"]),
        regression=None if regression is None else dict(regression),
        tuned_path=tuned_path,
        tuned_params=tuned,
        early_stopping_rounds=int(learners["early_stopping_rounds"]),
        max_rounds=int(learners["max_rounds"]),
        folds=int(protocol["folds"]),
        repeats=int(protocol["repeats"]),
        validation_share=float(protocol["validation_share"]),
        split_seed=int(protocol["split_seed"]),
        outcome_seed=int(protocol["outcome_seed"]),
        model_seed=int(protocol["model_seed"]),
        repeat_stride=int(protocol["repeat_stride"]),
        baseline_learner=baseline,
        candidates=candidates,
        primary_metrics=primary,
        alpha=float(comparisons["alpha"]),
        top_share=float(evaluation["top_share"]),
        grid_points=int(evaluation["grid_points"]),
        bootstrap_replicates=int(evaluation["bootstrap_replicates"]),
        bootstrap_seed=int(evaluation["bootstrap_seed"]),
        workers=int(parallel["workers"]),
        nthread=int(parallel["nthread"]),
        scenarios_dir=root / str(output["scenarios_dir"]),
        results_md=root / str(output["results_md"]),
        results_csv=root / str(output["results_csv"]),
        log_path=root / str(output["log"]),
        test_access=root / str(output["test_access"]),
        config_sha256=hash_files(*hashed),
    )


def evaluate_cell(settings: BenchmarkSettings, base: GeneratorBase, cell: Cell) -> dict[str, Any]:
    """All repeats of one scenario: per learner and metric the repeat mean, per-repeat values and bootstrap draws."""
    started = time.time()
    generator = settings.generator
    scenario = build_scenario(base, generator, cell)
    names = settings.learners
    labels = generator.labels
    customers = scenario.frame[CUSTOMER_COLUMN].to_numpy()
    unique, customer_index = np.unique(customers, return_inverse=True)
    weight_matrix = customer_weights(customer_index, unique.shape[0], settings.bootstrap_replicates, settings.bootstrap_seed)
    propensity = 1.0 - cell.control_share

    per_repeat: dict[str, dict[str, list[float]]] = {name: {key: [] for key in METRIC_KEYS} for name in names}
    ipw: dict[str, list[float]] = {name: [] for name in names}
    draw_sums = {name: {key: np.zeros(settings.bootstrap_replicates) for key in METRIC_KEYS} for name in names}
    for repeat in range(settings.repeats):
        shift = repeat * settings.repeat_stride
        frame = with_outcomes(scenario, settings.outcome_seed + shift)
        boosters = booster_settings(
            settings.booster_params,
            settings.model_seed + shift,
            settings.nthread,
            settings.early_stopping_rounds,
            settings.max_rounds,
            settings.regression,
        )
        predictions = cross_fit(frame, settings.specs, boosters, settings.folds, settings.validation_share, settings.split_seed + shift)
        for name in names:
            uplift, p_treated, p_control = predictions[name]
            rows = scored_rows(frame, uplift, p_treated, p_control, propensity, labels.persuadable_tau_at_least)
            prepared = PreparedScores(rows, settings.top_share, settings.grid_points)
            point = prepared.metrics()
            for key in METRIC_KEYS:
                per_repeat[name][key].append(point[key])
            ipw[name].append(prepared.ipw_policy_value())
            for key, values in bootstrap_metrics(prepared, weight_matrix).items():
                draw_sums[name][key] += values
    learners: dict[str, Any] = {}
    for name in names:
        metrics: dict[str, Any] = {}
        for key in METRIC_KEYS:
            draws = draw_sums[name][key] / settings.repeats
            low, high = percentile_interval(draws)
            metrics[key] = {
                "mean": float(np.nanmean(per_repeat[name][key])),
                "repeat_std": float(np.nanstd(per_repeat[name][key], ddof=1)) if settings.repeats > 1 else None,
                "ci_low": low,
                "ci_high": high,
                "draws": draws.tolist(),
            }
        learners[name] = {"metrics": metrics, "ipw_policy_value": float(np.nanmean(ipw[name]))}
    return {
        "schema_version": SCHEMA_VERSION,
        "config_sha256": settings.config_sha256,
        "scenario": scenario_name(cell, generator),
        "cell": {
            "id": cell.cell_id,
            "family": cell.family,
            "ate": cell.ate,
            "heterogeneity": cell.heterogeneity,
            "control_share": cell.control_share,
            "sample": cell.sample,
        },
        "effect": {key: value for key, value in scenario.effect.items() if key != "shape"},
        "repeats": settings.repeats,
        "learners": learners,
        "seconds": time.time() - started,
    }


def cell_path(settings: BenchmarkSettings, cell: Cell) -> Path:
    return settings.scenarios_dir / f"{cell.cell_id}.json"


def load_cell_result(settings: BenchmarkSettings, cell: Cell) -> dict[str, Any] | None:
    """The stored result of a cell when it was computed under this exact procedure, else None."""
    path = cell_path(settings, cell)
    if not path.exists():
        return None
    data = json.loads(path.read_text(encoding="utf-8"))
    if data.get("config_sha256") != settings.config_sha256 or data.get("schema_version") != SCHEMA_VERSION:
        return None
    return data


_WORKER: dict[str, Any] = {}


def _init_worker(config_path: str, root: str) -> None:
    settings = load_benchmark_settings(Path(config_path), Path(root))
    _WORKER["settings"] = settings
    _WORKER["base"] = load_or_build_base(settings.generator)


def _run_cell(cell: Cell) -> str:
    settings: BenchmarkSettings = _WORKER["settings"]
    result = evaluate_cell(settings, _WORKER["base"], cell)
    write_json(cell_path(settings, cell), result)
    return cell.cell_id


def log(settings: BenchmarkSettings, message: str) -> None:
    line = f"{datetime.now(UTC):%Y-%m-%d %H:%M:%S} {LOG_PREFIX} {message}"
    print(line, flush=True)
    settings.log_path.parent.mkdir(parents=True, exist_ok=True)
    with settings.log_path.open("a", encoding="utf-8", newline="\n") as handle:
        handle.write(line + "\n")


def require_tuned(settings: BenchmarkSettings) -> None:
    """Refuse a run whose learners need the frozen tuned parameters while that file does not exist yet."""
    if settings.tuned_params is None and any(spec.tuned for spec in settings.specs):
        raise FileNotFoundError(
            f"learners {[spec.id for spec in settings.specs if spec.tuned]} need the tuned parameters; run "
            "parley_ml.uplift.tuning first to write the frozen file"
        )


def run(
    config_path: Path,
    root: Path = ML_ROOT,
    reproduce: bool = False,
    only: list[str] | None = None,
    reason: str | None = None,
) -> dict[str, Any]:
    """Run (or resume) the whole grid and write the report. ``only`` limits the cells to those ids (smoke runs); ``reason``
    is recorded with the attempt in the access log."""
    from parley_ml.uplift.benchmark_report import write_report  # noqa: PLC0415 (report code imports this module)

    settings = load_benchmark_settings(config_path, root)
    require_tuned(settings)
    started = time.time()
    check_access(settings.test_access, settings.config_sha256, reproduce)
    attempt = record_attempt(settings.test_access, settings.config_sha256, reproduce, reason=reason)
    base = load_or_build_base(settings.generator)
    cells = settings.generator.cells()
    if only is not None:
        cells = [cell for cell in cells if cell.cell_id in only]
    pending = [cell for cell in cells if load_cell_result(settings, cell) is None]
    log(
        settings,
        f"config {settings.config_sha256[:12]} cells={len(cells)} pending={len(pending)} repeats={settings.repeats} "
        f"folds={settings.folds} learners={list(settings.learners)} workers={settings.workers}x{settings.nthread}",
    )
    settings.scenarios_dir.mkdir(parents=True, exist_ok=True)
    done = 0
    # Spawned, not forked: a forked worker inherits the OpenMP state of boosters already trained in this process and can
    # deadlock on Linux (fork is the default there; Windows always spawns).
    with ProcessPoolExecutor(
        max_workers=settings.workers,
        mp_context=multiprocessing.get_context(WORKER_START_METHOD),
        initializer=_init_worker,
        initargs=(str(config_path), str(root)),
    ) as pool:
        futures = {pool.submit(_run_cell, cell): cell for cell in pending}
        for future in as_completed(futures):
            future.result()
            done += 1
            log(settings, f"done {done}/{len(pending)} {futures[future].cell_id} elapsed={time.time() - started:.0f}s")
    results = [load_cell_result(settings, cell) for cell in cells]
    if any(item is None for item in results):
        raise RuntimeError("a scenario result is missing after the run")
    wall = time.time() - started
    write_report(settings, base.metadata, [item for item in results if item is not None], wall)
    update_attempt(
        settings.test_access,
        attempt,
        {"outcome": "completed", "cells": len(cells), "wall_seconds": round(wall, 1), "report": str(settings.results_md.name)},
    )
    log(settings, f"finished wall={wall:.0f}s report={settings.results_md}")
    return {"cells": len(cells), "wall_seconds": wall}


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Run the crm_uplift learner benchmark over the generator grid.")
    parser.add_argument("--config", required=True, type=Path, help="Path to crm_uplift_benchmark.yaml")
    parser.add_argument("--reproduce", action="store_true", help="Rerun or resume under the same config (recorded in the log)")
    parser.add_argument("--only", nargs="*", default=None, help="Cell ids to run (smoke runs); default is the whole grid")
    parser.add_argument("--reason", default=None, help="Reason recorded with this attempt in the test-access log")
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    run(config, reproduce=args.reproduce, only=args.only, reason=args.reason)


if __name__ == "__main__":
    main()
