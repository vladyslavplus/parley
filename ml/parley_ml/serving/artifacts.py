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

import json
import math
from collections.abc import Mapping
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Final

import xgboost as xgb
from pydantic import ValidationError

from parley_ml.datasets.checksums import sha256_file
from parley_ml.serving.clv import BetaGeoParameters, GammaGammaParameters
from parley_ml.serving.schemas import UPLIFT_FEATURE_ORDER, UPLIFT_RULE_KEYS, ModelEvaluation

MANIFEST_FILE: Final = "manifest.json"
MANIFEST_SCHEMA_VERSION: Final = 2
KIND_CLV: Final = "clv"
KIND_UPLIFT: Final = "uplift"
KINDS: Final[tuple[str, ...]] = (KIND_CLV, KIND_UPLIFT)
# Provenance of the generated placeholder. It is served only when no trained model is available for the kind.
PROVENANCE_STUB: Final = "stub"
# Research-only provenance is never served. Criteo-trained models stay out of the service by rule, not by convention.
SERVED_PROVENANCES: Final[tuple[str, ...]] = ("public_dataset", "semi_synthetic", PROVENANCE_STUB)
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
        candidates = self.available(kind)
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
        return ClvPayload(
            transactions=BetaGeoParameters(alpha=bg["alpha"], r=bg["r"], a=bg["a"], b=bg["b"]),
            spend=GammaGammaParameters(p=gg["p"], q=gg["q"], v=gg["v"]),
        )
    except (KeyError, TypeError, ValueError) as error:
        raise ArtifactError(CODE_LOAD_FAILED, f"parameters unusable: {type(error).__name__}") from error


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
        payload=payload,
    )


def _unavailable(directory: Path, error: ArtifactError) -> ModelInfo:
    try:
        manifest = json.loads((directory / MANIFEST_FILE).read_text(encoding="utf-8"))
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


def load_registry(root: Path, default_learners: Mapping[str, str] | None = None) -> Registry:
    """Load every ``<root>/<version>/`` directory. A directory that fails is listed as unavailable, never skipped."""
    _refuse_criteo_path(root)
    models: list[ModelInfo] = []
    if root.is_dir():
        for directory in sorted(p for p in root.iterdir() if p.is_dir()):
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
    return Registry(models=tuple(models), default_learners=dict(default_learners or {}))
