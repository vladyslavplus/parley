"""Configuration of the RQ1 protocol: ``configs/rq1_protocol.yaml``, ``configs/rq1_tuning.yaml`` and the frozen tuned parameters.

Paths in the configs are relative to ml/. The procedure hash is the hash of the protocol, tuning and tuned-parameter files in
that order (``parley_ml.uplift.test_access.hash_files``): every artifact of a run carries it.
"""

from __future__ import annotations

from collections.abc import Mapping
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Final

import json
import os

import yaml

from parley_ml.datasets.criteo import LABEL_COLUMNS
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.learners import (
    COMPONENT_DR_EFFECT,
    COMPONENT_DR_OUTCOME,
    COMPONENT_RESPONSE,
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_EFFECT,
    COMPONENT_X_OUTCOME,
    TUNABLE_PARAMS,
)
from parley_ml.uplift.test_access import code_sha256, hash_files
from parley_ml.uplift.tuned_params import COMPONENTS_KEY, validated_components

RESPONSE_LEARNER: Final = "response"
# Tuning order: the outcome component of each pair is chosen before its effect component.
TUNED_COMPONENTS: Final[tuple[str, ...]] = (
    COMPONENT_RESPONSE,
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_OUTCOME,
    COMPONENT_DR_OUTCOME,
    COMPONENT_X_EFFECT,
    COMPONENT_DR_EFFECT,
)
TUNED_PARAMS_HEADER: Final = (
    "# Frozen tuned hyperparameters of the RQ1 learners, written once by parley_ml.uplift.rq1_tuning (do not edit by hand).\n"
    "# One parameter set per outcome and learner component; keys not listed keep the shared settings of configs/rq1_protocol.yaml.\n"
    "# Rounds are not tuned: early stopping sets them.\n"
)
OUTCOMES_KEY: Final = "outcomes"
CONFIG_KEY: Final = "config_sha256"
PROCEDURE_FILE: Final = "procedure.json"


class ArtifactDirectoryError(ValueError):
    """An artifact directory holds results of another procedure, or of code that has changed since it was started."""


def bind_directory(directory: Path, name: str, procedure: str) -> None:
    """Bind an artifact directory to one config hash and to the code that produced it.

    The first call writes ``procedure.json`` with ``<name>_sha256`` (the config hash, from the configs only) and ``code_sha256``.
    Later calls must match both: a changed config or a changed uplift/evaluation source needs a fresh artifact directory.
    """
    path = directory / PROCEDURE_FILE
    code = code_sha256()
    key = f"{name}_sha256"
    if path.exists():
        recorded = json.loads(path.read_text(encoding="utf-8"))
        if recorded.get(key) != procedure:
            raise ArtifactDirectoryError(
                f"{directory} holds results of another procedure ({str(recorded.get(key))[:12]}); use a fresh artifact directory"
            )
        if recorded.get("code_sha256") != code:
            raise ArtifactDirectoryError("code changed since this directory was started; use a fresh artifact directory")
        return
    directory.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps({key: procedure, "code_sha256": code}, indent=2) + "\n", encoding="utf-8", newline="\n")
    os.replace(temporary, path)


def read_tuned_config_sha256(path: Path) -> str:
    """The config hash recorded in the frozen tuned-parameter file."""
    raw = _load_yaml(path)
    recorded = raw.get(CONFIG_KEY)
    if not isinstance(recorded, str) or not recorded:
        raise ValueError(f"{path}: '{CONFIG_KEY}' is missing")
    return recorded


@dataclass(frozen=True)
class Comparison:
    candidate: str
    baseline: str


@dataclass(frozen=True)
class Rq1Protocol:
    path: Path
    tuning_path: Path
    tuned_path: Path
    parquet: Path
    manifest: Path
    split_dir: Path
    features: tuple[str, ...]
    treatment: str
    outcomes: tuple[str, ...]
    primary_outcome: str
    primary_metric: str
    alpha: float
    fitted: tuple[str, ...]
    ensemble_id: str
    ensemble_members: tuple[str, ...]
    xgboost: Mapping[str, Any]
    regression: Mapping[str, Any]
    early_stopping_rounds: int
    max_rounds: int
    internal_folds: int
    nthread: int
    cv_folds: int
    cv_repeats: int
    cv_stop_share: float
    cv_split_seed: int
    cv_model_seed: int
    cv_repeat_stride: int
    final_stop_share: float
    final_split_seed: int
    final_model_seed: int
    grid_points: int
    uplift_share: float
    policy_shares: tuple[float, ...]
    deciles: int
    bootstrap_replicates: int
    bootstrap_seed: int
    metric_workers: int
    prior_access_logs: tuple[Path, ...]
    comparisons: tuple[Comparison, ...]
    artifacts_dir: Path
    results_md: Path
    results_csv: Path
    log_path: Path

    @property
    def cv_dir(self) -> Path:
        return self.artifacts_dir / "cv"

    @property
    def final_dir(self) -> Path:
        return self.artifacts_dir / "final"

    @property
    def tuning_dir(self) -> Path:
        return self.artifacts_dir / "tuning"

    @property
    def access_log(self) -> Path:
        return self.artifacts_dir / "test_access.json"

    @property
    def measure_path(self) -> Path:
        return self.artifacts_dir / "measure.json"

    @property
    def learners(self) -> tuple[str, ...]:
        """Every reported learner: the fitted ones, then the ensemble."""
        return (*self.fitted, self.ensemble_id)


@dataclass(frozen=True)
class Rq1Tuning:
    path: Path
    protocol_path: Path
    folds: int
    criterion_folds: tuple[int, ...]
    stop_folds: tuple[int, ...]
    split_seed: int
    model_seed: int
    search_seed: int
    candidates: int
    space: Mapping[str, tuple[Any, ...]]
    starts: Mapping[str, Mapping[str, Mapping[str, Any]]]
    candidates_dir: Path
    log_path: Path


def _mapping(container: Mapping[str, Any], key: str, where: str) -> Mapping[str, Any]:
    value = container.get(key)
    if not isinstance(value, Mapping):
        raise ValueError(f"{where}: section '{key}' is missing or not a mapping")
    return value


def _int(container: Mapping[str, Any], key: str, where: str) -> int:
    value = container.get(key)
    if isinstance(value, bool) or not isinstance(value, int):
        raise ValueError(f"{where}.{key} must be an integer")
    return value


def _float(container: Mapping[str, Any], key: str, where: str) -> float:
    value = container.get(key)
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f"{where}.{key} must be a number")
    return float(value)


def _str(container: Mapping[str, Any], key: str, where: str) -> str:
    value = container.get(key)
    if not isinstance(value, str) or not value:
        raise ValueError(f"{where}.{key} must be a non-empty string")
    return value


def _strs(container: Mapping[str, Any], key: str, where: str) -> tuple[str, ...]:
    value = container.get(key)
    if not isinstance(value, list) or not value or not all(isinstance(item, str) and item for item in value):
        raise ValueError(f"{where}.{key} must be a non-empty list of strings")
    return tuple(value)


def _load_yaml(path: Path) -> Mapping[str, Any]:
    raw = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(raw, Mapping):
        raise ValueError(f"{path} must hold a mapping")
    return raw


def _prior_logs(raw: Mapping[str, Any], root: Path, where: str) -> tuple[Path, ...]:
    value = raw.get("prior_access_logs")
    if not isinstance(value, list) or not all(isinstance(item, str) and item for item in value):
        raise ValueError(f"{where}: prior_access_logs must be a list of paths (it may be empty)")
    return tuple(root / item for item in value)


def load_protocol(path: Path, root: Path = ML_ROOT) -> Rq1Protocol:
    raw = _load_yaml(path)
    where = str(path)
    dataset = _mapping(raw, "dataset", where)
    primary = _mapping(raw, "primary", where)
    learners = _mapping(raw, "learners", where)
    ensemble = _mapping(learners, "ensemble", where)
    cv = _mapping(raw, "cv", where)
    final = _mapping(raw, "final", where)
    evaluation = _mapping(raw, "evaluation", where)
    outputs = _mapping(raw, "outputs", where)

    features = _strs(raw, "features", where)
    treatment = _str(raw, "treatment", where)
    leaked = sorted(set(features) & {treatment, *LABEL_COLUMNS})
    if leaked:
        raise ValueError(f"{where}: features must not be the treatment, an outcome label or exposure (post-treatment): {leaked}")

    outcomes = _strs(raw, "outcomes", where)
    if set(outcomes) != {"visit", "conversion"}:
        raise ValueError(f"{where}: outcomes must be visit and conversion")
    primary_outcome = _str(primary, "outcome", "primary")
    if primary_outcome not in outcomes:
        raise ValueError(f"{where}: primary.outcome must be one of the outcomes")
    fitted = _strs(learners, "fitted", "learners")
    if fitted[0] != RESPONSE_LEARNER or len(set(fitted)) != len(fitted):
        raise ValueError(f"{where}: learners.fitted starts with the response model and lists each learner once")
    members = _strs(ensemble, "members", "learners.ensemble")
    if not set(members) <= set(fitted):
        raise ValueError(f"{where}: ensemble members must be fitted learners")
    ensemble_id = _str(ensemble, "id", "learners.ensemble")
    reported = (*fitted, ensemble_id)

    comparisons = []
    raw_comparisons = raw.get("comparisons")
    if not isinstance(raw_comparisons, list):
        raise ValueError(f"{where}: comparisons must be a list")
    for item in raw_comparisons:
        if not isinstance(item, Mapping):
            raise ValueError(f"{where}: each comparison is a mapping with candidate and baseline")
        pair = Comparison(candidate=_str(item, "candidate", "comparisons"), baseline=_str(item, "baseline", "comparisons"))
        if pair.candidate not in reported or pair.baseline not in reported or pair.candidate == pair.baseline:
            raise ValueError(f"{where}: comparison {pair} names learners that are not reported")
        comparisons.append(pair)
    if not comparisons:
        raise ValueError(f"{where}: at least one comparison is required")

    xgboost = dict(_mapping(learners, "xgboost", where))
    if xgboost.get("device") not in ("cuda", "cpu") or xgboost.get("objective") != "binary:logistic":
        raise ValueError(f"{where}: learners.xgboost needs device cuda or cpu and the binary:logistic objective")
    if "max_depth" not in xgboost or "eta" not in xgboost:
        raise ValueError(f"{where}: learners.xgboost needs the shared max_depth and eta (tuned values override them)")
    policy_shares = tuple(float(value) for value in evaluation["policy_shares"])
    if not policy_shares or any(not 0.0 < value <= 1.0 for value in policy_shares):
        raise ValueError(f"{where}: evaluation.policy_shares must be in (0, 1]")

    def share(container: Mapping[str, Any], key: str, where_: str) -> float:
        value = _float(container, key, where_)
        if not 0.0 < value < 1.0:
            raise ValueError(f"{where_}.{key} must be in (0, 1)")
        return value

    folds = _int(cv, "folds", "cv")
    repeats = _int(cv, "repeats", "cv")
    if folds < 2 or repeats < 1:
        raise ValueError(f"{where}: cv needs folds >= 2 and repeats >= 1")
    return Rq1Protocol(
        path=path,
        tuning_path=root / _str(raw, "tuning_config", where),
        tuned_path=root / _str(raw, "tuned_params", where),
        parquet=root / _str(dataset, "parquet", "dataset"),
        manifest=root / _str(dataset, "manifest", "dataset"),
        split_dir=root / _str(dataset, "split_dir", "dataset"),
        features=features,
        treatment=treatment,
        outcomes=outcomes,
        primary_outcome=primary_outcome,
        primary_metric=_str(primary, "metric", "primary"),
        alpha=share(primary, "alpha", "primary"),
        fitted=fitted,
        ensemble_id=ensemble_id,
        ensemble_members=members,
        xgboost=xgboost,
        regression=dict(_mapping(learners, "regression", where)),
        early_stopping_rounds=_int(learners, "early_stopping_rounds", "learners"),
        max_rounds=_int(learners, "max_rounds", "learners"),
        internal_folds=_int(learners, "internal_folds", "learners"),
        nthread=_int(learners, "nthread", "learners"),
        cv_folds=folds,
        cv_repeats=repeats,
        cv_stop_share=share(cv, "stop_share", "cv"),
        cv_split_seed=_int(cv, "split_seed", "cv"),
        cv_model_seed=_int(cv, "model_seed", "cv"),
        cv_repeat_stride=_int(cv, "repeat_stride", "cv"),
        final_stop_share=share(final, "stop_share", "final"),
        final_split_seed=_int(final, "split_seed", "final"),
        final_model_seed=_int(final, "model_seed", "final"),
        grid_points=_int(evaluation, "grid_points", "evaluation"),
        uplift_share=share(evaluation, "uplift_share", "evaluation"),
        policy_shares=policy_shares,
        deciles=_int(evaluation, "deciles", "evaluation"),
        bootstrap_replicates=_int(evaluation, "bootstrap_replicates", "evaluation"),
        bootstrap_seed=_int(evaluation, "bootstrap_seed", "evaluation"),
        metric_workers=_int(evaluation, "metric_workers", "evaluation"),
        prior_access_logs=_prior_logs(raw, root, where),
        comparisons=tuple(comparisons),
        artifacts_dir=root / _str(outputs, "artifacts_dir", "outputs"),
        results_md=root / _str(outputs, "results_md", "outputs"),
        results_csv=root / _str(outputs, "results_csv", "outputs"),
        log_path=root / _str(outputs, "log", "outputs"),
    )


def load_tuning(path: Path, root: Path = ML_ROOT) -> Rq1Tuning:
    raw = _load_yaml(path)
    where = str(path)
    split = _mapping(raw, "split", where)
    search = _mapping(raw, "search", where)
    outputs = _mapping(raw, "outputs", where)
    folds = _int(split, "folds", "split")
    criterion_folds = tuple(int(value) for value in split["criterion_folds"])
    stop_folds = tuple(int(value) for value in split["stop_folds"])
    if not criterion_folds or not stop_folds or set(criterion_folds) & set(stop_folds):
        raise ValueError(f"{where}: criterion and stop folds must be non-empty and disjoint")
    if any(not 0 <= value < folds for value in (*criterion_folds, *stop_folds)) or len(criterion_folds) + len(stop_folds) >= folds:
        raise ValueError(f"{where}: criterion and stop folds must leave fitting folds out of {folds}")
    space = {str(key): tuple(values) for key, values in _mapping(search, "space", where).items()}
    if not space or set(space) - set(TUNABLE_PARAMS) or any(not values for values in space.values()):
        raise ValueError(f"{where}: search.space must list non-empty values of tunable keys {list(TUNABLE_PARAMS)}")
    candidates = _int(search, "candidates", "search")
    if candidates < 2:
        raise ValueError(f"{where}: search.candidates must be at least 2 (start point and draws)")
    starts = {outcome: {str(name): dict(params or {}) for name, params in components.items()} for outcome, components in
              _mapping(raw, "starts", where).items()}
    for outcome, components in starts.items():
        if set(components) != set(TUNED_COMPONENTS):
            raise ValueError(f"{where}: starts.{outcome} must list exactly the components {list(TUNED_COMPONENTS)}")
        for params in components.values():
            if set(params) - set(TUNABLE_PARAMS):
                raise ValueError(f"{where}: starts hold tunable keys only ({list(TUNABLE_PARAMS)})")
    return Rq1Tuning(
        path=path,
        protocol_path=root / _str(raw, "protocol_config", where),
        folds=folds,
        criterion_folds=criterion_folds,
        stop_folds=stop_folds,
        split_seed=_int(split, "seed", "split"),
        model_seed=_int(raw, "model_seed", where),
        search_seed=_int(search, "seed", "search"),
        candidates=candidates,
        space=space,
        starts=starts,
        candidates_dir=root / _str(outputs, "candidates_dir", "outputs"),
        log_path=root / _str(outputs, "log", "outputs"),
    )


def procedure_sha256(protocol: Rq1Protocol) -> str:
    """Hash of the protocol, tuning and tuned-parameter files. The tuned file must exist."""
    return hash_files(protocol.path, protocol.tuning_path, protocol.tuned_path)


def tuning_sha256(protocol: Rq1Protocol) -> str:
    """Hash of the tuning procedure (protocol and tuning files), written into the tuned-parameter file."""
    return hash_files(protocol.path, protocol.tuning_path)


def load_tuned_params(path: Path) -> dict[str, dict[str, dict[str, Any]]]:
    """outcome -> component -> tuned overrides, from the frozen file."""
    raw = _load_yaml(path)
    outcomes = raw.get(OUTCOMES_KEY)
    if not isinstance(outcomes, Mapping) or set(outcomes) != {"visit", "conversion"}:
        raise ValueError(f"{path}: '{OUTCOMES_KEY}' must hold visit and conversion")
    result: dict[str, dict[str, dict[str, Any]]] = {}
    for outcome, body in outcomes.items():
        if not isinstance(body, Mapping):
            raise ValueError(f"{path}: outcome {outcome} must be a mapping")
        result[str(outcome)] = validated_components(body.get(COMPONENTS_KEY), TUNED_COMPONENTS)
    return result


def tuned_params_text(chosen: Mapping[str, Mapping[str, Mapping[str, Any]]], config_sha256: str) -> str:
    """The frozen file body: header, the tuning procedure hash and the chosen parameters per outcome and component."""
    body = {
        CONFIG_KEY: config_sha256,
        OUTCOMES_KEY: {
            outcome: {COMPONENTS_KEY: validated_components(components, TUNED_COMPONENTS)}
            for outcome, components in chosen.items()
        },
    }
    return TUNED_PARAMS_HEADER + yaml.safe_dump(body, sort_keys=False)
