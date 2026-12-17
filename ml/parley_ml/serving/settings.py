"""Settings for the scoring service: a shared key and artifact directories from the environment, limits from YAML."""

from __future__ import annotations

from collections.abc import Mapping
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Final

import yaml

from parley_ml.serving.artifacts import UPLIFT_LEARNERS

ML_ROOT: Final = Path(__file__).resolve().parents[2]
SERVING_CONFIG: Final = ML_ROOT / "configs" / "serving.yaml"
KEY_ENV: Final = "PARLEY_ML_KEY"
ARTIFACTS_ENV: Final = "PARLEY_ML_ARTIFACTS_DIR"
ORG_ARTIFACTS_ENV: Final = "PARLEY_ML_ORG_ARTIFACTS_DIR"
DEFAULT_ARTIFACTS_DIR: Final = ML_ROOT / "artifacts" / "models"
ORG_ARTIFACTS_DIR_NAME: Final = "_org"
MAX_BATCH_SIZE_LIMIT: Final = 10_000
MAX_BATCH_SIZE_KEY: Final = "max_batch_size"
DEFAULT_LEARNERS_KEY: Final = "default_learners"
CLV_FIT_KEY: Final = "clv_fit"


@dataclass(frozen=True)
class ClvFitConfig:
    min_customers: int
    min_repeat_customers: int
    max_customers: int
    max_bootstrap_replicates: int
    default_bootstrap_replicates: int
    prior_sigma: float
    restart_scales: tuple[float, ...]
    max_relative_gradient: float
    line_search_max_relative_gradient: float
    max_relative_objective_gap: float
    min_bootstrap_success_ratio: float
    interval_level: float


@dataclass(frozen=True)
class ServingConfig:
    max_batch_size: int
    # Learner per model name, used when a request omits model_version. Each value is one of UPLIFT_LEARNERS.
    default_learners: Mapping[str, str] = field(default_factory=dict)
    clv_fit: ClvFitConfig = field(default_factory=lambda: _default_clv_fit())


@dataclass(frozen=True)
class ServiceSettings:
    key: str = ""
    artifacts_dir: Path = DEFAULT_ARTIFACTS_DIR
    config: ServingConfig = field(default_factory=lambda: ServingConfig(max_batch_size=1000))
    org_artifacts_dir: Path | None = None

    def __post_init__(self) -> None:
        if self.org_artifacts_dir is None:
            object.__setattr__(self, "org_artifacts_dir", self.artifacts_dir / ORG_ARTIFACTS_DIR_NAME)


def _default_clv_fit(path: Path = SERVING_CONFIG) -> ClvFitConfig:
    raw: Any = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(raw, dict):
        raise ValueError(f"{path} must hold a mapping")
    return _parse_clv_fit(raw.get(CLV_FIT_KEY))


def _default_learners(raw: Any) -> dict[str, str]:
    if not isinstance(raw, dict) or not raw:
        raise ValueError(f"{DEFAULT_LEARNERS_KEY} must map each model name to a learner")
    for model_name, learner in raw.items():
        if not isinstance(model_name, str) or not model_name:
            raise ValueError(f"{DEFAULT_LEARNERS_KEY} keys must be model names")
        if learner not in UPLIFT_LEARNERS:
            raise ValueError(f"{DEFAULT_LEARNERS_KEY}.{model_name} must be one of {list(UPLIFT_LEARNERS)}")
    return {str(model_name): str(learner) for model_name, learner in raw.items()}


def _parse_clv_fit(raw: Any) -> ClvFitConfig:
    if not isinstance(raw, dict):
        raise ValueError(f"{CLV_FIT_KEY} must be a mapping")
    required = (
        "min_customers",
        "min_repeat_customers",
        "max_customers",
        "max_bootstrap_replicates",
        "default_bootstrap_replicates",
        "prior_sigma",
        "restart_scales",
        "max_relative_gradient",
        "line_search_max_relative_gradient",
        "max_relative_objective_gap",
        "min_bootstrap_success_ratio",
        "interval_level",
    )
    missing = [key for key in required if key not in raw]
    if missing:
        raise ValueError(f"{CLV_FIT_KEY} misses {missing}")

    def integer(key: str) -> int:
        value = raw[key]
        if isinstance(value, bool) or not isinstance(value, int):
            raise ValueError(f"{CLV_FIT_KEY}.{key} must be an integer")
        return int(value)

    def number(key: str) -> float:
        value = raw[key]
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            raise ValueError(f"{CLV_FIT_KEY}.{key} must be a number")
        return float(value)

    min_customers = integer("min_customers")
    min_repeat = integer("min_repeat_customers")
    max_customers = integer("max_customers")
    max_replicates = integer("max_bootstrap_replicates")
    default_replicates = integer("default_bootstrap_replicates")
    if min_customers < 1 or min_repeat < 1:
        raise ValueError(f"{CLV_FIT_KEY} minimum customer counts must be positive")
    if max_customers < min_customers:
        raise ValueError(f"{CLV_FIT_KEY}.max_customers must be at least min_customers")
    if max_replicates < 1 or not 1 <= default_replicates <= max_replicates:
        raise ValueError(f"{CLV_FIT_KEY} bootstrap replicate limits are inconsistent")
    prior_sigma = number("prior_sigma")
    if prior_sigma <= 0:
        raise ValueError(f"{CLV_FIT_KEY}.prior_sigma must be positive")
    scales = raw["restart_scales"]
    if not isinstance(scales, list) or any(
        isinstance(scale, bool) or not isinstance(scale, (int, float)) or scale <= 0 or scale == 1.0
        for scale in scales
    ):
        raise ValueError(f"{CLV_FIT_KEY}.restart_scales must be positive factors other than 1")
    max_gradient = number("max_relative_gradient")
    line_search_max_gradient = number("line_search_max_relative_gradient")
    max_gap = number("max_relative_objective_gap")
    if max_gradient <= 0 or max_gap <= 0:
        raise ValueError(f"{CLV_FIT_KEY} optimizer tolerances must be positive")
    if not 0.0 < line_search_max_gradient <= max_gradient:
        raise ValueError(
            f"{CLV_FIT_KEY}.line_search_max_relative_gradient must be in (0, max_relative_gradient]"
        )
    success_ratio = number("min_bootstrap_success_ratio")
    if not 0.0 < success_ratio <= 1.0:
        raise ValueError(f"{CLV_FIT_KEY}.min_bootstrap_success_ratio must be in (0, 1]")
    interval_level = number("interval_level")
    if not 0.0 < interval_level < 1.0:
        raise ValueError(f"{CLV_FIT_KEY}.interval_level must be between 0 and 1")
    return ClvFitConfig(
        min_customers=min_customers,
        min_repeat_customers=min_repeat,
        max_customers=max_customers,
        max_bootstrap_replicates=max_replicates,
        default_bootstrap_replicates=default_replicates,
        prior_sigma=prior_sigma,
        restart_scales=tuple(float(scale) for scale in scales),
        max_relative_gradient=max_gradient,
        line_search_max_relative_gradient=line_search_max_gradient,
        max_relative_objective_gap=max_gap,
        min_bootstrap_success_ratio=success_ratio,
        interval_level=interval_level,
    )


def load_serving_config(path: Path = SERVING_CONFIG) -> ServingConfig:
    raw: Any = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(raw, dict):
        raise ValueError(f"{path} must hold a mapping")
    size = raw.get(MAX_BATCH_SIZE_KEY)
    if not isinstance(size, int) or isinstance(size, bool) or not 1 <= size <= MAX_BATCH_SIZE_LIMIT:
        raise ValueError(f"{MAX_BATCH_SIZE_KEY} must be an integer from 1 to {MAX_BATCH_SIZE_LIMIT}")
    default_learners = _default_learners(raw.get(DEFAULT_LEARNERS_KEY))
    return ServingConfig(
        max_batch_size=size,
        default_learners=default_learners,
        clv_fit=_parse_clv_fit(raw.get(CLV_FIT_KEY)),
    )


def load_settings(environ: Mapping[str, str], config_path: Path = SERVING_CONFIG) -> ServiceSettings:
    """Read the shared key and artifact directories. The service refuses to start without a key."""
    key = environ.get(KEY_ENV, "")
    if not key.strip():
        raise RuntimeError(f"{KEY_ENV} is not set; the scoring service refuses to start without a shared key")
    artifacts = environ.get(ARTIFACTS_ENV, "").strip()
    artifacts_dir = Path(artifacts) if artifacts else DEFAULT_ARTIFACTS_DIR
    org_artifacts = environ.get(ORG_ARTIFACTS_ENV, "").strip()
    org_artifacts_dir = Path(org_artifacts) if org_artifacts else artifacts_dir / ORG_ARTIFACTS_DIR_NAME
    return ServiceSettings(
        key=key,
        artifacts_dir=artifacts_dir,
        org_artifacts_dir=org_artifacts_dir,
        config=load_serving_config(config_path),
    )
