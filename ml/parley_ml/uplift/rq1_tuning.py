"""Hyperparameter tuning of the RQ1 learners on the full Criteo training split.

Per outcome and learner component: 12 candidates (candidate 0 is the start point of configs/rq1_tuning.yaml, 11 seeded draws from
its search space). Criteria use observed outcomes only and the training split only: the validation and test splits are never
read here. Inside the training split, rows are split into stratified folds: a criterion part, an early-stopping part and a
fitting part (80 %). The lowest mean criterion wins; a tie goes to the earlier candidate.

Output: configs/rq1_tuned_params.yaml, written once after every candidate is done. Every candidate result is stored in its own
file under artifacts/rq1/tuning, so an interrupted run continues without refitting finished candidates.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.rq1_tuning --config configs/rq1_tuning.yaml
"""

from __future__ import annotations

import argparse
import json
import time
import traceback
from collections.abc import Mapping
from dataclasses import replace
from pathlib import Path
from typing import Any, Final

import numpy as np

from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import (
    COMPONENT_DR_EFFECT,
    COMPONENT_DR_OUTCOME,
    COMPONENT_RESPONSE,
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_EFFECT,
    COMPONENT_X_OUTCOME,
    fit_arm_models,
)
from parley_ml.uplift.rq1_config import (
    RESPONSE_LEARNER,
    ArtifactDirectoryError,
    bind_directory,
    TUNED_COMPONENTS,
    Rq1Protocol,
    Rq1Tuning,
    load_protocol,
    load_tuning,
    tuned_params_text,
    tuning_sha256,
)
from parley_ml.uplift.rq1_data import TRAIN, Rq1Rows, outcome_strata, read_rows, stratified_folds
from parley_ml.uplift.rq1_learners import LEARNER_OF_COMPONENT, booster_settings, build_learner, capped_boosters, write_text_atomic
from parley_ml.uplift.test_access import AccessLogError, append_attempt, update_attempt
from parley_ml.uplift.tuning import arm_logloss, imputed_effect_mse, pooled_logloss, pseudo_outcome_mse

LOG_PREFIX: Final = "[rq1 tuning]"
PURPOSE_TUNING: Final = "tuning"
COMPLETED: Final = "completed"
CRITERION_KEY: Final = "criterion"
CAPPED_KEY: Final = "capped_boosters"
CANDIDATE_FILE_PATTERN: Final = "c{index:02d}.json"


class TuningDirectoryError(ValueError):
    """The candidates directory holds results of another tuning configuration."""


def log(tuning: Rq1Tuning, message: str) -> None:
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')} {LOG_PREFIX} {message}"
    print(line, flush=True)
    tuning.log_path.parent.mkdir(parents=True, exist_ok=True)
    with tuning.log_path.open("a", encoding="utf-8", newline="\n") as handle:
        handle.write(line + "\n")


def candidate_list(start: Mapping[str, Any], space: Mapping[str, tuple[Any, ...]], count: int, seed: list[int]) -> list[dict[str, Any]]:
    """Candidate 0 is ``start``; the other ``count - 1`` are draws from ``space`` with one seeded generator per component."""
    rng = np.random.default_rng(seed)
    candidates: list[dict[str, Any]] = [dict(start)]
    for _ in range(count - 1):
        candidates.append({key: values[int(rng.integers(len(values)))] for key, values in space.items()})
    return candidates


def split_training(rows: Rq1Rows, outcome: str, tuning: Rq1Tuning) -> tuple[SplitArrays, SplitArrays, SplitArrays]:
    """(fit, stop, criterion) splits of the training rows, stratified by treatment and the outcome of the run."""
    strata = outcome_strata(rows.treatment, rows.labels[outcome])
    folds = stratified_folds(strata, tuning.folds, tuning.split_seed)
    criterion = np.isin(folds, tuning.criterion_folds)
    stop = np.isin(folds, tuning.stop_folds)
    fit = ~(criterion | stop)
    return (
        rows.subset(np.flatnonzero(fit)).as_split("fit", outcome),
        rows.subset(np.flatnonzero(stop)).as_split("stop", outcome),
        rows.subset(np.flatnonzero(criterion)).as_split("criterion", outcome),
    )


def component_criterion(
    component: str,
    params: Mapping[str, Any],
    outcome: str,
    chosen: Mapping[str, Mapping[str, Any]],
    splits: tuple[SplitArrays, SplitArrays, SplitArrays],
    protocol: Rq1Protocol,
    tuning: Rq1Tuning,
) -> tuple[float, list[str]]:
    """Criterion of one component under one candidate (lower is better, observed outcomes only) and the booster keys whose
    early stopping did not fire before max_rounds."""
    fit, stop, criterion = splits
    settings = booster_settings(protocol, tuning.model_seed)
    if component == COMPONENT_RESPONSE:
        learner = build_learner(RESPONSE_LEARNER, {component: params}, protocol)
        learner.fit(fit, stop, outcome, settings)
        probability = learner.score(criterion.features)
        treated = criterion.treatment == 1
        value = pooled_logloss(criterion.outcome(outcome)[treated], probability[treated])
        return value, capped_boosters(learner)
    if component in (COMPONENT_X_OUTCOME, COMPONENT_DR_OUTCOME):
        # The arm models alone: the X- and DR-learners fit exactly these arm models before their effect models.
        arm_settings = replace(settings, params={**settings.params, **params})
        treated_model, control_model = fit_arm_models(
            fit.features, fit.treatment, fit.outcome(outcome), stop, stop.outcome(outcome), arm_settings
        )
        predicted = np.where(
            criterion.treatment == 1,
            treated_model.predict(criterion.features),
            control_model.predict(criterion.features),
        )
        capped = [name for name, model in (("treated", treated_model), ("control", control_model)) if model.hit_max_rounds]
        return pooled_logloss(criterion.outcome(outcome), predicted), capped
    if component in (COMPONENT_S, COMPONENT_T):
        learner = build_learner(LEARNER_OF_COMPONENT[component], {component: params}, protocol)
        learner.fit(fit, stop, outcome, settings)
        return arm_logloss(learner, criterion, outcome), capped_boosters(learner)
    if component == COMPONENT_X_EFFECT:
        learner = build_learner(
            LEARNER_OF_COMPONENT[component], {COMPONENT_X_OUTCOME: chosen[COMPONENT_X_OUTCOME], COMPONENT_X_EFFECT: params}, protocol
        )
        learner.fit(fit, stop, outcome, settings)
        return imputed_effect_mse(learner, criterion, outcome), capped_boosters(learner)
    if component == COMPONENT_DR_EFFECT:
        learner = build_learner(
            LEARNER_OF_COMPONENT[component], {COMPONENT_DR_OUTCOME: chosen[COMPONENT_DR_OUTCOME], COMPONENT_DR_EFFECT: params}, protocol
        )
        learner.fit(fit, stop, outcome, settings)
        return pseudo_outcome_mse(learner, criterion, outcome), capped_boosters(learner)
    raise ValueError(f"unknown tuned component {component!r}")


def check_candidates_directory(directory: Path, config_sha256: str) -> None:
    """Every candidates directory belongs to one tuning hash and to the code that started it; a resume after a config or code
    change must not reuse old candidates."""
    try:
        bind_directory(directory, "tuning", config_sha256)
    except ArtifactDirectoryError as error:
        raise TuningDirectoryError(str(error)) from error


def run(config_path: Path, root: Path = ML_ROOT, reason: str | None = None) -> dict[str, Any]:
    tuning = load_tuning(config_path, root)
    protocol = load_protocol(tuning.protocol_path, root)
    if protocol.tuned_path.exists():
        raise FileExistsError(f"{protocol.tuned_path} exists: the tuned parameters are frozen once; a new tuning needs a new protocol")
    config_hash = tuning_sha256(protocol)
    check_candidates_directory(tuning.candidates_dir, config_hash)
    attempt = append_attempt(
        protocol.access_log,
        {"mode": "fit", "purpose": PURPOSE_TUNING, "config_sha256": config_hash, "opened_test_split": False},
        reason=reason,
    )
    rows = read_rows(protocol, (TRAIN,))[TRAIN]
    log(tuning, f"config {config_hash[:12]} train_rows={rows.rows} candidates={tuning.candidates} outcomes={list(protocol.outcomes)}")
    chosen: dict[str, dict[str, dict[str, Any]]] = {}
    summary: dict[str, dict[str, dict[str, float | int]]] = {}
    for outcome_index, outcome in enumerate(protocol.outcomes):
        splits = split_training(rows, outcome, tuning)
        chosen[outcome] = {}
        summary[outcome] = {}
        log(tuning, f"{outcome} fit={splits[0].rows} stop={splits[1].rows} criterion={splits[2].rows}")
        for component_index, component in enumerate(TUNED_COMPONENTS):
            start = tuning.starts[outcome][component]
            candidates = candidate_list(
                start, tuning.space, tuning.candidates, [tuning.search_seed, outcome_index, component_index]
            )
            values: list[float] = []
            directory = tuning.candidates_dir / outcome / component
            for index, params in enumerate(candidates):
                path = directory / CANDIDATE_FILE_PATTERN.format(index=index)
                if path.exists():
                    stored = json.loads(path.read_text(encoding="utf-8"))
                    value = float(stored[CRITERION_KEY])
                    capped = list(stored[CAPPED_KEY])
                else:
                    started = time.perf_counter()
                    value, capped = component_criterion(component, params, outcome, chosen[outcome], splits, protocol, tuning)
                    write_text_atomic(
                        path,
                        json.dumps({"component": component, "outcome": outcome, "candidate": index, "params": params,
                                    CRITERION_KEY: value, "hit_max_rounds": bool(capped), CAPPED_KEY: capped,
                                    "seconds": round(time.perf_counter() - started, 1)}, indent=2) + "\n",
                    )
                if capped:
                    log(tuning, f"WARNING {outcome} {component} candidate {index}: booster(s) {capped} reached max_rounds={protocol.max_rounds}")
                values.append(value if np.isfinite(value) else float("inf"))
                log(tuning, f"{outcome} {component} candidate {index} criterion={values[-1]:.6f} params={params}")
            best = int(np.argmin(values))  # the first minimum wins ties
            chosen[outcome][component] = dict(candidates[best])
            summary[outcome][component] = {"chosen_candidate": best, "criterion": values[best], "start_criterion": values[0]}
            log(tuning, f"{outcome} {component} chosen candidate {best}: {chosen[outcome][component]}")
        del splits
    text = tuned_params_text(chosen, config_hash)
    write_text_atomic(protocol.tuned_path, text)
    update_attempt(protocol.access_log, attempt, {"outcome": COMPLETED, "tuned_params": protocol.tuned_path.name})
    log(tuning, f"wrote {protocol.tuned_path}")
    return {"tuned_path": protocol.tuned_path, "chosen": chosen, "summary": summary}


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Tune the RQ1 learners on the Criteo training split.")
    parser.add_argument("--config", required=True, type=Path, help="Path to configs/rq1_tuning.yaml")
    parser.add_argument("--reason", default=None, help="Reason recorded with this attempt in the access log")
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    tuning = load_tuning(config)
    try:
        run(config, reason=args.reason)
    except BaseException as error:
        log(tuning, f"FAILED tuning: {type(error).__name__}: {error}")
        log(tuning, traceback.format_exc().rstrip())
        if isinstance(error, (AccessLogError, TuningDirectoryError)):
            raise SystemExit(str(error)) from error
        raise


if __name__ == "__main__":
    main()
