"""Artifact registry for the scoring service.

Each artifact is a directory ``<root>/<version>/`` holding ``manifest.json`` and the files it lists. Manifest schema 2:
``schema_version``, ``model_name``, ``version``, ``kind`` (``clv`` or ``uplift``), ``feature_schema_version``,
``provenance``, ``trained_at``, ``metrics`` and ``files`` (relative path -> sha256 of the file). Every listed file must
match its checksum before the model is loaded. A model that fails a check is reported as unavailable with a stable
code and is never loaded; the other models keep working.

An uplift artifact names its learner in the manifest (``learner``). The S-learner is one booster (``model.ubj``) whose
feature 0 is the treatment flag, then ``feature_order``. The T-learner is two boosters (``treated.ubj``, ``control.ubj``)
over ``feature_order``. The flag is never part of ``feature_order``.
"""

from __future__ import annotations

import hashlib
import json
import math
import os
import shutil
import tempfile
import uuid
from collections.abc import Mapping
from dataclasses import dataclass, field
from datetime import date
from pathlib import Path
from typing import Any, Final

import xgboost as xgb
from pydantic import ValidationError

from parley_ml.datasets.checksums import sha256_file, write_json
from parley_ml.serving.clv import BetaGeoParameters, GammaGammaParameters, PosteriorDraws, parse_posterior_draws
from parley_ml.serving.schemas import UPLIFT_FEATURE_ORDER, UPLIFT_RULE_KEYS, ModelEvaluation

MANIFEST_FILE: Final = "manifest.json"
MANIFEST_SCHEMA_VERSION: Final = 2
KIND_CLV: Final = "clv"
KIND_UPLIFT: Final = "uplift"
KINDS: Final[tuple[str, ...]] = (KIND_CLV, KIND_UPLIFT)
# Provenance of the generated placeholder. It is served only when no trained model is available for the kind.
PROVENANCE_STUB: Final = "stub"
# Provenance of a model trained on one organization's order summaries through POST /fit/clv.
PROVENANCE_ORG_ORDERS: Final = "org_orders"
# Research-only provenance is never served. Criteo-trained models stay out of the service by rule, not by convention.
SERVED_PROVENANCES: Final[tuple[str, ...]] = ("public_dataset", "semi_synthetic", PROVENANCE_STUB, PROVENANCE_ORG_ORDERS)
ORG_ARTIFACTS_DIR_NAME: Final = "_org"
ORG_CLV_MODEL_NAME: Final = "clv_bgnbd_gg"
CLV_FEATURE_SCHEMA_VERSION: Final = 1
PARAMETERS_FILE: Final = "parameters.json"
ORG_VERSION_HASH_CHARS: Final = 7
ORG_ID_HEX_CHARS: Final = 8
REQUIRED_MANIFEST_KEYS: Final[tuple[str, ...]] = (
    "schema_version",
    "model_name",
    "version",
    "kind",
    "feature_schema_version",
    "provenance",
    "trained_at",
    "files",
)
UPLIFT_LEARNER_S: Final = "s_learner"
UPLIFT_LEARNER_T: Final = "t_learner"
UPLIFT_LEARNER_X: Final = "x_learner"
UPLIFT_LEARNER_DR: Final = "dr_learner"
UPLIFT_LEARNER_ENSEMBLE: Final = "ensemble"
# Calibrated variants are served names of their own (the manifest ``learner``), so a calibrated and an uncalibrated model
# never share one.
UPLIFT_LEARNER_S_ISOTONIC: Final = "s_learner_isotonic"
UPLIFT_LEARNER_T_ISOTONIC: Final = "t_learner_isotonic"
UPLIFT_LEARNERS: Final[tuple[str, ...]] = (
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_X,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_S_ISOTONIC,
    UPLIFT_LEARNER_T_ISOTONIC,
)
UPLIFT_MODEL_FILE: Final = "model.ubj"  # S-learner: one booster over the treatment flag and the features
UPLIFT_TREATED_FILE: Final = "treated.ubj"  # T-learner: response booster of the treated arm
UPLIFT_CONTROL_FILE: Final = "control.ubj"  # T-learner: response booster of the control arm
UPLIFT_X_MU_TREATED_FILE: Final = "x_mu_treated.ubj"  # X-learner: outcome booster of the treated arm
UPLIFT_X_MU_CONTROL_FILE: Final = "x_mu_control.ubj"  # X-learner: outcome booster of the control arm
UPLIFT_X_TAU_TREATED_FILE: Final = "x_tau_treated.ubj"  # X-learner: effect booster fit on treated rows (tau1)
UPLIFT_X_TAU_CONTROL_FILE: Final = "x_tau_control.ubj"  # X-learner: effect booster fit on control rows (tau0)
UPLIFT_DR_MU_TREATED_FILE: Final = "dr_mu_treated.ubj"  # DR-learner: outcome booster of the treated arm
UPLIFT_DR_MU_CONTROL_FILE: Final = "dr_mu_control.ubj"  # DR-learner: outcome booster of the control arm
UPLIFT_DR_EFFECT_FILE: Final = "dr_effect.ubj"  # DR-learner: regressor on the pseudo-outcome
UPLIFT_X_FILES: Final[tuple[str, ...]] = (
    UPLIFT_X_MU_TREATED_FILE,
    UPLIFT_X_MU_CONTROL_FILE,
    UPLIFT_X_TAU_TREATED_FILE,
    UPLIFT_X_TAU_CONTROL_FILE,
)
UPLIFT_DR_FILES: Final[tuple[str, ...]] = (UPLIFT_DR_MU_TREATED_FILE, UPLIFT_DR_MU_CONTROL_FILE, UPLIFT_DR_EFFECT_FILE)
UPLIFT_CALIBRATION_FILE: Final = "calibration.json"  # isotonic arm-calibration tables (piecewise-linear x, y), by arm
UPLIFT_LEARNER_FILES: Final[dict[str, tuple[str, ...]]] = {
    UPLIFT_LEARNER_S: (UPLIFT_MODEL_FILE,),
    UPLIFT_LEARNER_T: (UPLIFT_TREATED_FILE, UPLIFT_CONTROL_FILE),
    UPLIFT_LEARNER_X: UPLIFT_X_FILES,
    UPLIFT_LEARNER_DR: UPLIFT_DR_FILES,
    # The ensemble stores every member's boosters; the file names are distinct per member.
    UPLIFT_LEARNER_ENSEMBLE: (
        UPLIFT_MODEL_FILE,
        UPLIFT_TREATED_FILE,
        UPLIFT_CONTROL_FILE,
        *UPLIFT_X_FILES,
        *UPLIFT_DR_FILES,
    ),
    UPLIFT_LEARNER_S_ISOTONIC: (UPLIFT_MODEL_FILE, UPLIFT_CALIBRATION_FILE),
    UPLIFT_LEARNER_T_ISOTONIC: (UPLIFT_TREATED_FILE, UPLIFT_CONTROL_FILE, UPLIFT_CALIBRATION_FILE),
}
UPLIFT_TREATED_SHARE_KEY: Final = "treated_share"  # manifest: constant treated share of X, DR and the ensemble
UPLIFT_MEMBERS_KEY: Final = "members"  # manifest: the ensemble's member families, in this order
UPLIFT_MEMBER_S: Final = "s"
UPLIFT_MEMBER_T: Final = "t"
UPLIFT_MEMBER_X: Final = "x"
UPLIFT_MEMBER_DR: Final = "dr"
UPLIFT_ENSEMBLE_MEMBERS: Final[tuple[str, ...]] = (UPLIFT_MEMBER_S, UPLIFT_MEMBER_T, UPLIFT_MEMBER_X, UPLIFT_MEMBER_DR)
UPLIFT_LEARNERS_WITH_TREATED_SHARE: Final[tuple[str, ...]] = (UPLIFT_LEARNER_X, UPLIFT_LEARNER_DR, UPLIFT_LEARNER_ENSEMBLE)
CALIBRATION_ARM_TREATED: Final = "treated"
CALIBRATION_ARM_CONTROL: Final = "control"
UPLIFT_CALIBRATION_ARMS: Final[tuple[str, ...]] = (CALIBRATION_ARM_TREATED, CALIBRATION_ARM_CONTROL)
EVALUATION_FILE: Final = "evaluation.json"  # optional: the quality report of a trained uplift model
CLV_FILES: Final[tuple[str, ...]] = ("parameters.json",)
# Segment thresholds, in the manifest. Mapping (first match): uplift below the do-not-disturb threshold ->
# do_not_disturb; uplift at or above the persuadable threshold -> persuadable; control rate at or above the sure-thing
# threshold -> sure_thing; otherwise lost_cause. The keys are published in /models as ``segment_rules``.

# Stable model status codes (reported in /models, never in score errors).
CODE_MANIFEST_INVALID: Final = "ml.model.manifest_invalid"
CODE_SCHEMA_UNSUPPORTED: Final = "ml.model.schema_unsupported"
CODE_FILE_MISSING: Final = "ml.model.file_missing"
CODE_CHECKSUM_MISMATCH: Final = "ml.model.checksum_mismatch"
CODE_LOAD_FAILED: Final = "ml.model.load_failed"
CODE_PROVENANCE_NOT_SERVED: Final = "ml.model.provenance_not_served"
CODE_FEATURE_ORDER_MISMATCH: Final = "ml.model.feature_order_mismatch"


class ArtifactError(Exception):
    """A model directory cannot be served. ``code`` is one of the ``ml.model.*`` status codes."""

    def __init__(self, code: str, detail: str) -> None:
        super().__init__(detail)
        self.code = code
        self.detail = detail


@dataclass(frozen=True)
class UpliftPayload:
    learner: str  # one of UPLIFT_LEARNERS
    boosters: dict[str, xgb.Booster]  # keyed by the learner's file name (UPLIFT_LEARNER_FILES)
    rules: dict[str, float]
    calibration: dict[str, Any] | None  # isotonic tables by arm (x, y lists) when the learner is calibrated, else None
    treated_share: float | None = None  # constant propensity of X, DR and the ensemble; None for S and T


@dataclass(frozen=True)
class ClvPayload:
    transactions: BetaGeoParameters
    spend: GammaGammaParameters
    posterior_draws: PosteriorDraws | None = None


@dataclass(frozen=True)
class ModelInfo:
    model_name: str
    version: str
    kind: str
    feature_schema_version: int
    provenance: str
    trained_at: str
    metrics: dict[str, Any]
    status: str  # "available" or "unavailable"
    error_code: str | None
    segment_rules: dict[str, float] | None = None  # uplift only; None when the kind has no segment rules
    learner: str | None = None  # uplift only; the manifest's learner when it names a known one
    evaluation: ModelEvaluation | None = None  # only for an artifact that lists a verified evaluation.json
    organization_id: str | None = None  # owning organization UUID for tenant-trained models; None for platform models
    payload: UpliftPayload | ClvPayload | None = field(default=None, repr=False)

    @property
    def available(self) -> bool:
        return self.status == "available" and self.payload is not None


@dataclass(frozen=True)
class Registry:
    models: tuple[ModelInfo, ...]
    # Learner served per model name when a request omits the version, from configs/serving.yaml.
    default_learners: Mapping[str, str] = field(default_factory=dict)

    def available(self, kind: str) -> list[ModelInfo]:
        return [m for m in self.models if m.kind == kind and m.available]

    def find(self, version: str) -> ModelInfo | None:
        return next((m for m in self.models if m.version == version), None)

    def default(self, kind: str) -> ModelInfo | None:
        """The model used when a request omits the version.

        Trained models come first; a stub is considered only when nothing trained exists. Among the trained ones, those
        whose learner is the configured default learner of their model name win. The newest (by trained_at, then
        version) of the remaining pool is returned.
        """
        candidates = [model for model in self.available(kind) if model.organization_id is None]
        if not candidates:
            return None
        trained = [m for m in candidates if m.provenance != PROVENANCE_STUB]
        pool = trained or candidates
        preferred = [
            m for m in pool if m.learner is not None and self.default_learners.get(m.model_name) == m.learner
        ]
        return max(preferred or pool, key=lambda m: (m.trained_at, m.version))

    def loaded_count(self) -> int:
        return sum(1 for m in self.models if m.available)


def _read_manifest(directory: Path) -> dict[str, Any]:
    try:
        manifest = json.loads((directory / MANIFEST_FILE).read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"manifest unreadable: {type(error).__name__}") from error
    if not isinstance(manifest, dict):
        raise ArtifactError(CODE_MANIFEST_INVALID, "manifest is not an object")
    missing = [key for key in REQUIRED_MANIFEST_KEYS if key not in manifest]
    if missing:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"manifest misses {missing}")
    if manifest["schema_version"] != MANIFEST_SCHEMA_VERSION:
        raise ArtifactError(CODE_SCHEMA_UNSUPPORTED, f"manifest schema {manifest['schema_version']!r} is not served")
    if manifest["kind"] not in KINDS:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"unknown kind {manifest['kind']!r}")
    if manifest["provenance"] not in SERVED_PROVENANCES:
        raise ArtifactError(CODE_PROVENANCE_NOT_SERVED, f"provenance {manifest['provenance']!r} is not served")
    return manifest


def _verified_path(directory: Path, relative: str, expected_sha256: str) -> Path:
    path = Path(relative)
    if path.is_absolute() or ".." in path.parts or path.name != relative:
        raise ArtifactError(CODE_MANIFEST_INVALID, "manifest lists a file outside its directory")
    target = directory / relative
    if not target.is_file():
        raise ArtifactError(CODE_FILE_MISSING, f"listed file {relative} is missing")
    if sha256_file(target) != expected_sha256:
        raise ArtifactError(CODE_CHECKSUM_MISMATCH, f"checksum of {relative} does not match the manifest")
    return target


def _listed_files(manifest: dict[str, Any], required: tuple[str, ...]) -> dict[str, str]:
    files = manifest["files"]
    if not isinstance(files, dict) or not all(isinstance(v, str) for v in files.values()):
        raise ArtifactError(CODE_MANIFEST_INVALID, "files must map names to sha256 strings")
    missing = [name for name in required if name not in files]
    if missing:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"manifest files misses {missing}")
    return files


def _load_clv(directory: Path, manifest: dict[str, Any]) -> ClvPayload:
    files = _listed_files(manifest, CLV_FILES)
    verified = {name: _verified_path(directory, name, digest) for name, digest in files.items()}
    try:
        parameters = json.loads(verified["parameters.json"].read_text(encoding="utf-8"))
        bg = parameters["bg_nbd"]
        gg = parameters["gamma_gamma"]
        raw_draws = parameters.get("posterior_draws")
        posterior_draws = parse_posterior_draws(raw_draws) if raw_draws is not None else None
        return ClvPayload(
            transactions=BetaGeoParameters(alpha=bg["alpha"], r=bg["r"], a=bg["a"], b=bg["b"]),
            spend=GammaGammaParameters(p=gg["p"], q=gg["q"], v=gg["v"]),
            posterior_draws=posterior_draws,
        )
    except (KeyError, TypeError, ValueError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, f"parameters unusable: {type(error).__name__}") from error


def _organization_id(manifest: dict[str, Any]) -> str | None:
    """Validate the optional owning organization UUID of a manifest; None means a platform model."""
    value = manifest.get("organization_id")
    if value is None:
        return None
    if not isinstance(value, str):
        raise ArtifactError(CODE_MANIFEST_INVALID, "organization_id must be a UUID string or null")
    try:
        parsed = uuid.UUID(value)
    except (ValueError, AttributeError) as error:
        raise ArtifactError(CODE_MANIFEST_INVALID, "organization_id must be a UUID string or null") from error
    return str(parsed)


def _declared_learner(manifest: dict[str, Any]) -> str | None:
    """The uplift learner the manifest names, or None when it names none this service knows."""
    learner = manifest.get("learner")
    if manifest.get("kind") == KIND_UPLIFT and isinstance(learner, str) and learner in UPLIFT_LEARNER_FILES:
        return learner
    return None


def _treated_share(manifest: dict[str, Any], learner: str) -> float | None:
    """The constant treated share of an X, DR or ensemble artifact (randomized assignment); None for S and T."""
    if learner not in UPLIFT_LEARNERS_WITH_TREATED_SHARE:
        return None
    share = manifest.get(UPLIFT_TREATED_SHARE_KEY)
    if isinstance(share, bool) or not isinstance(share, (int, float)) or not 0.0 < share < 1.0:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"{learner} needs {UPLIFT_TREATED_SHARE_KEY} in (0, 1)")
    return float(share)


def _check_members(manifest: dict[str, Any], learner: str) -> None:
    if learner == UPLIFT_LEARNER_ENSEMBLE and manifest.get(UPLIFT_MEMBERS_KEY) != list(UPLIFT_ENSEMBLE_MEMBERS):
        raise ArtifactError(CODE_MANIFEST_INVALID, f"ensemble {UPLIFT_MEMBERS_KEY} must be {list(UPLIFT_ENSEMBLE_MEMBERS)}")


def _isotonic_table(raw: Any) -> dict[str, list[float]]:
    """One arm's table, checked as the training side checks it: finite, equal length, x increasing, y non-decreasing."""
    try:
        xs = [float(value) for value in raw["x"]]
        ys = [float(value) for value in raw["y"]]
    except (KeyError, TypeError, ValueError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, "isotonic table unusable") from error
    increasing = all(later > earlier for earlier, later in zip(xs, xs[1:]))
    non_decreasing = all(later >= earlier for earlier, later in zip(ys, ys[1:]))
    if not xs or len(xs) != len(ys) or not increasing or not non_decreasing:
        raise ArtifactError(CODE_LOAD_FAILED, "isotonic table must have increasing x and non-decreasing y")
    if not all(math.isfinite(value) for value in (*xs, *ys)):
        raise ArtifactError(CODE_LOAD_FAILED, "isotonic table must hold finite numbers")
    return {"x": xs, "y": ys}


def _load_calibration(path: Path) -> dict[str, dict[str, list[float]]]:
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, "calibration file unreadable") from error
    if not isinstance(raw, dict) or set(raw) != set(UPLIFT_CALIBRATION_ARMS):
        raise ArtifactError(CODE_LOAD_FAILED, f"calibration must hold {list(UPLIFT_CALIBRATION_ARMS)}")
    return {arm: _isotonic_table(raw[arm]) for arm in UPLIFT_CALIBRATION_ARMS}


def _load_uplift(directory: Path, manifest: dict[str, Any]) -> UpliftPayload:
    learner = _declared_learner(manifest)
    if learner is None:
        raise ArtifactError(CODE_MANIFEST_INVALID, f"learner must be one of {list(UPLIFT_LEARNERS)}")
    names = UPLIFT_LEARNER_FILES[learner]
    files = _listed_files(manifest, names)
    feature_order = manifest.get("feature_order")
    if not isinstance(feature_order, list) or [str(name) for name in feature_order] != list(UPLIFT_FEATURE_ORDER):
        raise ArtifactError(
            CODE_FEATURE_ORDER_MISMATCH,
            f"feature_order must be {list(UPLIFT_FEATURE_ORDER)}",
        )
    rules = manifest.get("segment_rules")
    if not isinstance(rules, dict) or any(key not in rules for key in UPLIFT_RULE_KEYS):
        raise ArtifactError(CODE_MANIFEST_INVALID, f"segment_rules must define {list(UPLIFT_RULE_KEYS)}")
    treated_share = _treated_share(manifest, learner)
    _check_members(manifest, learner)
    paths = {name: _verified_path(directory, name, files[name]) for name in names}
    calibration: dict[str, Any] | None = None
    if UPLIFT_CALIBRATION_FILE in paths:
        calibration = _load_calibration(paths[UPLIFT_CALIBRATION_FILE])
    boosters: dict[str, xgb.Booster] = {}
    try:
        for name, path in paths.items():
            if name == UPLIFT_CALIBRATION_FILE:
                continue
            booster = xgb.Booster()
            booster.load_model(str(path))
            booster.set_param({"device": "cpu"})
            boosters[name] = booster
    except (xgb.core.XGBoostError, OSError, ValueError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, "booster file could not be loaded") from error
    return UpliftPayload(
        learner=learner,
        boosters=boosters,
        rules={k: float(rules[k]) for k in UPLIFT_RULE_KEYS},
        calibration=calibration,
        treated_share=treated_share,
    )


def _load_evaluation(directory: Path, manifest: dict[str, Any]) -> ModelEvaluation | None:
    """The evaluation report when the manifest lists it. A listed file must match its checksum and the contract."""
    files = manifest["files"]
    if not isinstance(files, dict) or EVALUATION_FILE not in files:
        return None
    path = _verified_path(directory, EVALUATION_FILE, files[EVALUATION_FILE])
    try:
        evaluation = ModelEvaluation.model_validate_json(path.read_text(encoding="utf-8"))
    except (OSError, ValidationError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, "evaluation file does not match the contract") from error
    if evaluation.model_version != str(manifest["version"]):
        raise ArtifactError(CODE_LOAD_FAILED, "evaluation file belongs to another model version")
    return evaluation


def load_model_directory(directory: Path) -> ModelInfo:
    """Verify and load one artifact directory. Raises ``ArtifactError`` when it cannot be served."""
    manifest = _read_manifest(directory)
    kind = manifest["kind"]
    organization_id = _organization_id(manifest)
    if manifest["provenance"] == PROVENANCE_ORG_ORDERS and organization_id is None:
        raise ArtifactError(CODE_MANIFEST_INVALID, "org_orders provenance requires an organization_id")
    payload = _load_clv(directory, manifest) if kind == KIND_CLV else _load_uplift(directory, manifest)
    evaluation = _load_evaluation(directory, manifest)
    metrics = manifest.get("metrics")
    if metrics is None:
        metrics = manifest.get("evaluation", {}).get("metrics", {})
    return ModelInfo(
        model_name=str(manifest["model_name"]),
        version=str(manifest["version"]),
        kind=kind,
        feature_schema_version=int(manifest["feature_schema_version"]),
        provenance=str(manifest["provenance"]),
        trained_at=str(manifest["trained_at"]),
        metrics=dict(metrics),
        status="available",
        error_code=None,
        segment_rules=payload.rules if isinstance(payload, UpliftPayload) else None,
        learner=payload.learner if isinstance(payload, UpliftPayload) else None,
        evaluation=evaluation,
        organization_id=organization_id,
        payload=payload,
    )


def _unavailable(directory: Path, error: ArtifactError) -> ModelInfo:
    try:
        manifest = json.loads((directory / MANIFEST_FILE).read_text(encoding="utf-8"))
        try:
            organization_id = _organization_id(manifest)
        except ArtifactError:
            organization_id = None
        return ModelInfo(
            model_name=str(manifest.get("model_name", "unknown")),
            version=str(manifest.get("version", directory.name)),
            kind=str(manifest.get("kind", "unknown")),
            feature_schema_version=int(manifest.get("feature_schema_version", 0)),
            provenance=str(manifest.get("provenance", "unknown")),
            trained_at=str(manifest.get("trained_at", "")),
            metrics={},
            status="unavailable",
            error_code=error.code,
            learner=_declared_learner(manifest),
            organization_id=organization_id,
        )
    except (OSError, ValueError, TypeError, AttributeError):
        return ModelInfo(
            model_name="unknown",
            version=directory.name,
            kind="unknown",
            feature_schema_version=0,
            provenance="unknown",
            trained_at="",
            metrics={},
            status="unavailable",
            error_code=error.code,
        )


def _refuse_criteo_path(path: Path) -> None:
    """Criteo data never reaches the serving path, whatever the manifest says."""
    if any("criteo" in part.lower() for part in path.resolve().parts):
        raise ValueError("the scoring service never reads Criteo paths")


def _scan_models(root: Path, models: list[ModelInfo], *, skip_org_directory: bool) -> None:
    if not root.is_dir():
        return
    for directory in sorted(path for path in root.iterdir() if path.is_dir()):
        if directory.name.startswith("."):
            continue
        if skip_org_directory and directory.name == ORG_ARTIFACTS_DIR_NAME:
            continue
        if not (directory / MANIFEST_FILE).exists():
            continue
        try:
            models.append(load_model_directory(directory))
        except ArtifactError as error:
            models.append(_unavailable(directory, error))
        except (KeyError, TypeError, ValueError, OSError) as error:
            # A manifest that is readable but malformed. Listed as unavailable; the other models still load.
            unexpected = ArtifactError(CODE_MANIFEST_INVALID, f"manifest unusable: {type(error).__name__}")
            models.append(_unavailable(directory, unexpected))


def load_registry(
    artifacts_dir: Path,
    default_learners: Mapping[str, str] | None = None,
    org_artifacts_dir: Path | None = None,
) -> Registry:
    """Load every ``<root>/<version>/`` directory from the platform root and the organization root.

    A directory that fails is listed as unavailable, never skipped. The reserved ``_org`` subdirectory of the
    platform root is scanned only through ``org_artifacts_dir``.
    """
    _refuse_criteo_path(artifacts_dir)
    models: list[ModelInfo] = []
    _scan_models(artifacts_dir, models, skip_org_directory=True)
    if org_artifacts_dir is not None:
        _refuse_criteo_path(org_artifacts_dir)
        if org_artifacts_dir.resolve() != artifacts_dir.resolve():
            _scan_models(org_artifacts_dir, models, skip_org_directory=False)
    return Registry(models=tuple(models), default_learners=dict(default_learners or {}))


def _quantize_for_digest(value: Any, digits: int = 3) -> Any:
    """Round floats before hashing the version so harmless optimizer last-bit differences do not change versions."""
    if isinstance(value, float):
        return round(value, digits)
    if isinstance(value, dict):
        return {key: _quantize_for_digest(item, digits) for key, item in value.items()}
    if isinstance(value, list):
        return [_quantize_for_digest(item, digits) for item in value]
    return value


def write_org_clv_artifact(
    org_artifacts_dir: Path,
    organization_id: uuid.UUID | str,
    bg: BetaGeoParameters,
    gg: GammaGammaParameters,
    draws: PosteriorDraws,
    diagnostics: Mapping[str, Any],
    horizon_days: int,
    trained_at: str,
) -> Path:
    """Atomically write ``<org_artifacts_dir>/clv_bgnbd_gg-org-<org hex 8>-<yyyymmdd>-<hash 7>/``."""
    org = uuid.UUID(str(organization_id))
    version_date = date.fromisoformat(str(trained_at)[:10])
    parameters = {
        "bg_nbd": {"alpha": bg.alpha, "r": bg.r, "a": bg.a, "b": bg.b},
        "gamma_gamma": {"p": gg.p, "q": gg.q, "v": gg.v},
        "posterior_draws": {
            "method": draws.method,
            "count": draws.count,
            "bg_nbd": {
                "alpha": [float(value) for value in draws.bg_alpha],
                "r": [float(value) for value in draws.bg_r],
                "a": [float(value) for value in draws.bg_a],
                "b": [float(value) for value in draws.bg_b],
            },
            "gamma_gamma": {
                "p": [float(value) for value in draws.gg_p],
                "q": [float(value) for value in draws.gg_q],
                "v": [float(value) for value in draws.gg_v],
            },
        },
    }
    manifest_metrics = {str(key): value for key, value in diagnostics.items()}
    content_identity = {
        "organization_id": str(org),
        "horizon_days": int(horizon_days),
        "parameters": parameters,
        "diagnostics": manifest_metrics,
    }
    stable_identity = _quantize_for_digest(content_identity)
    identity_bytes = json.dumps(stable_identity, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode(
        "utf-8"
    )
    digest = hashlib.sha256(identity_bytes).hexdigest()
    version = (
        f"{ORG_CLV_MODEL_NAME}-org-{org.hex[:ORG_ID_HEX_CHARS]}-{version_date:%Y%m%d}-"
        f"{digest[:ORG_VERSION_HASH_CHARS]}"
    )
    manifest = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "model_name": ORG_CLV_MODEL_NAME,
        "version": version,
        "kind": KIND_CLV,
        "feature_schema_version": CLV_FEATURE_SCHEMA_VERSION,
        "provenance": PROVENANCE_ORG_ORDERS,
        "organization_id": str(org),
        "trained_at": str(trained_at),
        "horizon_days": int(horizon_days),
        "uncertainty_method": draws.method,
        "metrics": manifest_metrics,
        "method": {
            "fit": "MAP in log-parameter space (L-BFGS-B with weak log-normal prior, multi-start check)",
            "posterior": f"customer bootstrap draws ({draws.count} succeeded replicates, warm-started)",
            "closed_form": "parley_ml.serving.clv: BG/NBD expected purchases and P(alive); Gamma-Gamma expected spend",
            "value_definition": "expected purchase days over the horizon times expected spend, undiscounted",
        },
        "files": {PARAMETERS_FILE: ""},
    }
    org_artifacts_dir.mkdir(parents=True, exist_ok=True)
    temporary = Path(tempfile.mkdtemp(prefix=f".{version}.", dir=org_artifacts_dir))
    try:
        write_json(temporary / PARAMETERS_FILE, parameters)
        manifest["files"] = {PARAMETERS_FILE: sha256_file(temporary / PARAMETERS_FILE)}
        write_json(temporary / MANIFEST_FILE, manifest)
        target = org_artifacts_dir / version
        backup: Path | None = None
        if target.exists():
            backup = org_artifacts_dir / f".{version}.replaced-{uuid.uuid4().hex}"
            os.replace(target, backup)
        try:
            os.replace(temporary, target)
        except BaseException:
            if backup is not None and backup.exists() and not target.exists():
                os.replace(backup, target)
            raise
        if backup is not None and backup.exists():
            shutil.rmtree(backup, ignore_errors=True)
        return target
    finally:
        if temporary.exists():
            shutil.rmtree(temporary, ignore_errors=True)
