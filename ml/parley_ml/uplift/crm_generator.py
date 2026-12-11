"""Semi-synthetic generator of ``crm_uplift`` scenarios (pipeline and model benchmark, not an effect estimate).

Real: the monthly panel of covariates and the baseline outcome Y0 (``crm_panel``). Simulated: the effect of a message.

1. ``p0(x)``: out-of-fold XGBoost probability of the real outcome, cross-fitted by customer (:func:`fit_baseline`).
2. ``delta(x)``: a logit-scale effect from one of the configured families (:func:`fit_shape`), with an intercept and a scale
   solved so that the mean true effect hits the target ATE and the std of the true effect hits ``heterogeneity * ATE``
   (:func:`solve_effect`).
3. ``p1 = sigmoid(logit p0 + delta)``, ``tau = p1 - p0``. Y1 is coupled to the real Y0 (:func:`couple_outcomes`): if
   ``p1 >= p0`` a buyer stays a buyer and a non-buyer converts with probability ``(p1 - p0) / (1 - p0)``; if ``p1 < p0``
   a non-buyer stays a non-buyer and a buyer stays with probability ``p1 / p0``. With ``E[Y0 | x] = p0`` this gives
   ``E[Y1 | x] = p1``: ``p0 + (1 - p0) * (p1 - p0) / (1 - p0) = p1`` and ``p0 * p1 / p0 = p1``. The coupling keeps the real
   outcome and makes a positive effect only add purchases and a negative effect only remove them.
4. The arm comes from the shared holdout algorithm (``experiments/holdout.py``) with the scenario's control share; the
   observed outcome is Y1 for the treated arm and Y0 for control.

Everything is configured in ``configs/crm_uplift_generator.yaml`` and fixed before any learner is fit on the data.
"""

from __future__ import annotations

import hashlib
import itertools
import json
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Final

import numpy as np
import pandas as pd
import xgboost as xgb
import yaml
from scipy.optimize import brentq
from scipy.special import expit, logit
from sklearn.metrics import brier_score_loss, log_loss, roc_auc_score

from parley_ml.datasets.checksums import sha256_file, write_json
from parley_ml.experiments.holdout import ARM_HOLDOUT, assign_arm
from parley_ml.features.crm import FEATURE_FIELDS
from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_panel import (
    BASELINE_OUTCOME_COLUMN,
    CONTACT_COLUMN,
    CUSTOMER_COLUMN,
    SNAPSHOT_COLUMN,
    PanelSettings,
    build_panel,
    load_customer_refs,
    load_demo_orders,
)

ARM_TREATED: Final = 1
ARM_CONTROL: Final = 0
P0_COLUMN: Final = "p0"
DELTA_COLUMN: Final = "delta"
P1_COLUMN: Final = "p1"
TAU_COLUMN: Final = "tau"
ARM_COLUMN: Final = "arm"
Y1_COLUMN: Final = "y1"
OUTCOME_COLUMN: Final = "outcome"
PRODUCT_SCENARIO: Final = "product"
BPS_PER_UNIT: Final = 10_000
PANEL_FILE: Final = "panel.parquet"
METADATA_FILE: Final = "metadata.json"
SEGMENT_LABELS: Final[tuple[str, ...]] = ("persuadable", "sure_thing", "lost_cause", "do_not_disturb")
FAMILIES: Final[tuple[str, ...]] = ("linear", "interaction", "nonlinear", "sparse", "mixed_sign")
SHAPE_TANH: Final = "tanh"
SHAPE_QUADRATIC: Final = "quadratic"
SHAPE_SINE: Final = "sine"
SEED_MODULUS: Final = 2**32
SCALE_START: Final = 0.05
SCALE_LIMIT: Final = 400.0
INTERCEPT_BOUND: Final = 40.0
SOLVER_XTOL: Final = 1e-10
ASSIGNMENT_SEED_PREFIX: Final = "crm-uplift-generator"


class GeneratorError(ValueError):
    """A scenario cannot be generated as configured."""


@dataclass(frozen=True)
class BaselineSettings:
    folds: int
    seed: int
    clip_low: float
    clip_high: float
    rounds: int
    params: dict[str, Any]
    calibration_bins: int


@dataclass(frozen=True)
class Cell:
    """One cell of the scenario grid."""

    family: str
    ate: float
    heterogeneity: str
    control_share: float
    sample: str

    @property
    def cell_id(self) -> str:
        return (
            f"{self.family}__ate{self.ate:g}__het_{self.heterogeneity}"
            f"__ctl{round(self.control_share * 100)}__n_{self.sample}"
        )


@dataclass(frozen=True)
class TrueLabels:
    do_not_disturb_tau_at_most: float
    persuadable_tau_at_least: float
    sure_thing_p0_at_least: float


@dataclass(frozen=True)
class GeneratorConfig:
    export_dir: Path
    generated_dir: Path
    panel: PanelSettings
    baseline: BaselineSettings
    effect_features: tuple[str, ...]
    z_clip: float
    families: dict[str, dict[str, Any]]
    ate_tolerance: float
    heterogeneity_tolerance: float
    grid_families: tuple[str, ...]
    grid_ates: tuple[float, ...]
    heterogeneity_levels: dict[str, float]
    grid_control_shares: tuple[float, ...]
    sample_levels: dict[str, float]
    product: Cell
    labels: TrueLabels
    seed_base: int
    config_sha256: str

    def cells(self) -> list[Cell]:
        """Every grid cell in a fixed order: family, ATE, heterogeneity, control share, sample."""
        return [
            Cell(family, ate, heterogeneity, control, sample)
            for family in self.grid_families
            for ate in self.grid_ates
            for heterogeneity in self.heterogeneity_levels
            for control in self.grid_control_shares
            for sample in self.sample_levels
        ]


def load_generator_config(path: Path, root: Path = ML_ROOT) -> GeneratorConfig:
    raw_bytes = path.read_bytes()
    raw = yaml.safe_load(raw_bytes.decode("utf-8"))
    baseline = raw["baseline"]
    params = dict(baseline["xgboost"])
    params["seed"] = int(baseline["seed"])
    clip_low, clip_high = (float(value) for value in baseline["probability_clip"])
    if not 0.0 < clip_low < clip_high < 1.0:
        raise GeneratorError("baseline.probability_clip must satisfy 0 < low < high < 1")
    panel = raw["panel"]
    grid = raw["grid"]
    product = raw["product"]
    labels = raw["true_labels"]
    families = {str(name): dict(spec) for name, spec in raw["families"].items()}
    config = GeneratorConfig(
        export_dir=root / str(raw["data"]["demo_export_dir"]),
        generated_dir=root / str(raw["data"]["generated_dir"]),
        panel=PanelSettings(
            min_history_days=int(panel["min_history_days"]),
            outcome_window_days=int(panel["outcome_window_days"]),
            step_months=int(panel["step_months"]),
        ),
        baseline=BaselineSettings(
            folds=int(baseline["folds"]),
            seed=int(baseline["seed"]),
            clip_low=clip_low,
            clip_high=clip_high,
            rounds=int(baseline["rounds"]),
            params=params,
            calibration_bins=int(baseline["calibration_bins"]),
        ),
        effect_features=tuple(str(name) for name in raw["effect_features"]),
        z_clip=float(raw["z_clip"]),
        families=families,
        ate_tolerance=float(raw["tolerance"]["ate_absolute"]),
        heterogeneity_tolerance=float(raw["tolerance"]["heterogeneity_relative"]),
        grid_families=tuple(str(name) for name in grid["families"]),
        grid_ates=tuple(float(value) for value in grid["ate"]),
        heterogeneity_levels={str(key): float(value) for key, value in grid["heterogeneity"].items()},
        grid_control_shares=tuple(float(value) for value in grid["control_share"]),
        sample_levels={str(key): float(value) for key, value in grid["sample"].items()},
        product=Cell(
            family=str(product["family"]),
            ate=float(product["ate"]),
            heterogeneity=str(product["heterogeneity"]),
            control_share=float(product["control_share"]),
            sample=str(product["sample"]),
        ),
        labels=TrueLabels(
            do_not_disturb_tau_at_most=float(labels["do_not_disturb_tau_at_most"]),
            persuadable_tau_at_least=float(labels["persuadable_tau_at_least"]),
            sure_thing_p0_at_least=float(labels["sure_thing_p0_at_least"]),
        ),
        seed_base=int(raw["seeds"]["base"]),
        config_sha256=hashlib.sha256(raw_bytes).hexdigest(),
    )
    _validate(config)
    return config


def _validate(config: GeneratorConfig) -> None:
    unknown = [name for name in config.grid_families if name not in FAMILIES or name not in config.families]
    if unknown:
        raise GeneratorError(f"grid families {unknown} are not configured families of {list(FAMILIES)}")
    if config.product not in config.cells():
        raise GeneratorError("the product scenario must be a cell of the grid")
    if any(name not in FEATURE_FIELDS for name in config.effect_features):
        raise GeneratorError("effect_features must be feature-schema-1 fields")


def derive_seed(base: int, *parts: object) -> int:
    """A stable 32-bit seed from the base seed and labels (no Python ``hash``, which varies between processes)."""
    text = ":".join([str(base), *(str(part) for part in parts)])
    return int.from_bytes(hashlib.sha256(text.encode("utf-8")).digest()[:8], "big") % SEED_MODULUS


# --- baseline p0(x) -------------------------------------------------------------------------------------------------


def customer_folds(customers: np.ndarray, folds: int, seed: int) -> dict[str, int]:
    """Customer -> fold id: a seeded permutation of the unique customers dealt out round-robin."""
    unique = np.unique(customers)
    order = np.random.default_rng(seed).permutation(unique.shape[0])
    return {str(unique[index]): position % folds for position, index in enumerate(order)}


def fit_baseline(panel: pd.DataFrame, settings: BaselineSettings) -> tuple[np.ndarray, dict[str, Any]]:
    """Out-of-fold probability of the real outcome (clipped) and its quality: AUC, log loss, Brier, calibration bins."""
    features = panel[list(FEATURE_FIELDS)].to_numpy(dtype=np.float32)
    labels = panel[BASELINE_OUTCOME_COLUMN].to_numpy(dtype=int)
    fold_of = customer_folds(panel[CUSTOMER_COLUMN].to_numpy(), settings.folds, settings.seed)
    fold = np.array([fold_of[str(customer)] for customer in panel[CUSTOMER_COLUMN]])
    predicted = np.zeros(len(panel), dtype=float)
    for index in range(settings.folds):
        held = fold == index
        booster = xgb.train(
            settings.params,
            xgb.DMatrix(features[~held], label=labels[~held]),
            num_boost_round=settings.rounds,
        )
        predicted[held] = booster.predict(xgb.DMatrix(features[held]))
    clipped = np.clip(predicted, settings.clip_low, settings.clip_high)
    return clipped, baseline_quality(clipped, labels, settings.calibration_bins)


def baseline_quality(probability: np.ndarray, labels: np.ndarray, bins: int) -> dict[str, Any]:
    """Out-of-fold quality of the baseline: ranking (AUC), proper scores against the prevalence, calibration by bin."""
    prevalence = float(np.mean(labels))
    order = np.argsort(probability, kind="stable")
    groups = np.array_split(order, bins)
    table = [
        {
            "bin": index + 1,
            "rows": int(group.shape[0]),
            "predicted": float(np.mean(probability[group])),
            "observed": float(np.mean(labels[group])),
        }
        for index, group in enumerate(groups)
    ]
    weights = np.array([item["rows"] for item in table], dtype=float) / probability.shape[0]
    gap = np.array([abs(item["predicted"] - item["observed"]) for item in table])
    return {
        "rows": int(probability.shape[0]),
        "prevalence": prevalence,
        "mean_predicted": float(np.mean(probability)),
        "auc": float(roc_auc_score(labels, probability)),
        "log_loss": float(log_loss(labels, probability)),
        "log_loss_prevalence": float(log_loss(labels, np.full(labels.shape, prevalence))),
        "brier": float(brier_score_loss(labels, probability)),
        "brier_prevalence": float(brier_score_loss(labels, np.full(labels.shape, prevalence))),
        "expected_calibration_error": float(np.sum(weights * gap)),
        "calibration": table,
    }


# --- generator base: panel + p0 + standardization --------------------------------------------------------------------


@dataclass(frozen=True)
class GeneratorBase:
    """The cached panel with the baseline probability, the standardized effect features and the generator metadata."""

    panel: pd.DataFrame  # customer_ref, contact_id, t0, FEATURE_FIELDS, y0, p0
    z: np.ndarray  # (rows, len(effect_features)), standardized and clipped
    metadata: dict[str, Any]


def standardize(
    panel: pd.DataFrame, features: tuple[str, ...], z_clip: float, constants: dict[str, dict[str, float]] | None = None
) -> tuple[np.ndarray, dict[str, dict[str, float]]]:
    """log1p, then z-score with the panel mean and std (or the given constants), then clip to +-``z_clip``."""
    values = panel[list(features)].to_numpy(dtype=float)
    if np.any(values < 0.0):
        raise GeneratorError("effect features must be non-negative for the log1p transform")
    transformed = np.log1p(values)
    if constants is None:
        constants = {
            name: {"mean": float(transformed[:, index].mean()), "std": float(transformed[:, index].std())}
            for index, name in enumerate(features)
        }
    if any(item["std"] <= 0.0 for item in constants.values()):
        raise GeneratorError("an effect feature is constant in the panel; remove it from effect_features")
    means = np.array([constants[name]["mean"] for name in features])
    stds = np.array([constants[name]["std"] for name in features])
    return np.clip((transformed - means) / stds, -z_clip, z_clip), constants


def _base_identity(config: GeneratorConfig) -> dict[str, str]:
    return {
        "config_sha256": config.config_sha256,
        "demo_export_manifest_sha256": sha256_file(config.export_dir / "manifest.json"),
    }


def build_base(config: GeneratorConfig) -> GeneratorBase:
    orders = load_demo_orders(config.export_dir)
    panel = build_panel(orders, load_customer_refs(config.export_dir), config.panel)
    probability, quality = fit_baseline(panel, config.baseline)
    panel[P0_COLUMN] = probability
    z, constants = standardize(panel, config.effect_features, config.z_clip)
    snapshots = sorted(panel[SNAPSHOT_COLUMN].unique())
    metadata = {
        **_base_identity(config),
        "rows": int(len(panel)),
        "customers": int(panel[CUSTOMER_COLUMN].nunique()),
        "snapshots": [pd.Timestamp(value).isoformat() for value in snapshots],
        "outcome_window_days": config.panel.outcome_window_days,
        "baseline_rate": float(panel[BASELINE_OUTCOME_COLUMN].mean()),
        "effect_features": list(config.effect_features),
        "standardization": {"transform": "log1p", "z_clip": config.z_clip, "constants": constants},
        "baseline": quality,
    }
    return GeneratorBase(panel=panel, z=z, metadata=metadata)


def load_or_build_base(config: GeneratorConfig) -> GeneratorBase:
    """Load the cached base when it was built from this config and export, otherwise build and cache it."""
    directory = config.generated_dir
    panel_path, metadata_path = directory / PANEL_FILE, directory / METADATA_FILE
    if panel_path.exists() and metadata_path.exists():
        metadata = json.loads(metadata_path.read_text(encoding="utf-8"))
        if all(metadata.get(key) == value for key, value in _base_identity(config).items()):
            panel = pd.read_parquet(panel_path)
            z, _ = standardize(panel, config.effect_features, config.z_clip, metadata["standardization"]["constants"])
            return GeneratorBase(panel=panel, z=z, metadata=metadata)
    base = build_base(config)
    directory.mkdir(parents=True, exist_ok=True)
    base.panel.to_parquet(panel_path, index=False)
    write_json(metadata_path, base.metadata)
    return base


# --- effect families ------------------------------------------------------------------------------------------------


def fit_shape(family: str, spec: dict[str, Any], z: np.ndarray, rng: np.random.Generator) -> dict[str, Any]:
    """Draw the coefficients of a family and standardize its raw score on ``z``. The result is JSON-able.

    ``f`` is the raw score; ``shape_values`` returns ``(f - mean) / std`` with the mean and std stored here.
    """
    dimension = z.shape[1]
    sd = float(spec["coefficient_sd"])
    shape: dict[str, Any] = {"family": family}
    if family == "linear":
        shape["weights"] = (rng.normal(0.0, sd, dimension)).tolist()
    elif family == "interaction":
        pairs = list(itertools.combinations(range(dimension), 2))
        count = int(spec["pairs"])
        chosen = rng.choice(len(pairs), size=count, replace=False)
        shape["pairs"] = [list(pairs[index]) for index in chosen]
        shape["coefficients"] = rng.normal(0.0, sd, count).tolist()
    elif family == "nonlinear":
        count = int(spec["terms"])
        shapes = [str(name) for name in spec["shapes"]]
        shape["terms"] = [
            {
                "feature": int(rng.integers(0, dimension)),
                "shape": shapes[int(rng.integers(0, len(shapes)))],
                "coefficient": float(rng.normal(0.0, sd)),
            }
            for _ in range(count)
        ]
        shape["sine_frequency"] = float(spec["sine_frequency"])
    elif family == "sparse":
        active = rng.choice(dimension, size=int(spec["features"]), replace=False)
        weights = np.zeros(dimension)
        weights[active] = rng.normal(0.0, sd, active.shape[0])
        shape["weights"] = weights.tolist()
    elif family == "mixed_sign":
        weights = rng.normal(0.0, sd, dimension)
        projection = z @ weights
        shape["weights"] = weights.tolist()
        shape["negative_region_share"] = float(spec["negative_region_share"])
        shape["sharpness"] = float(spec["sharpness"])
        shape["threshold"] = float(np.quantile(projection, shape["negative_region_share"]))
    else:
        raise GeneratorError(f"unknown family {family!r}")
    raw = _raw_score(shape, z)
    spread = float(raw.std())
    if spread <= 0.0:
        raise GeneratorError(f"family {family} produced a constant score")
    shape["score_mean"] = float(raw.mean())
    shape["score_std"] = spread
    return shape


def _raw_score(shape: dict[str, Any], z: np.ndarray) -> np.ndarray:
    family = shape["family"]
    if family in ("linear", "sparse"):
        return z @ np.asarray(shape["weights"])
    if family == "interaction":
        return sum(
            coefficient * z[:, first] * z[:, second]
            for (first, second), coefficient in zip(shape["pairs"], shape["coefficients"], strict=True)
        )
    if family == "nonlinear":
        total = np.zeros(z.shape[0])
        for term in shape["terms"]:
            column = z[:, term["feature"]]
            if term["shape"] == SHAPE_TANH:
                value = np.tanh(column)
            elif term["shape"] == SHAPE_QUADRATIC:
                value = column**2 - 1.0
            elif term["shape"] == SHAPE_SINE:
                value = np.sin(shape["sine_frequency"] * column)
            else:
                raise GeneratorError(f"unknown nonlinear shape {term['shape']!r}")
            total += term["coefficient"] * value
        return total
    if family == "mixed_sign":
        projection = z @ np.asarray(shape["weights"])
        return np.tanh(shape["sharpness"] * (projection - shape["threshold"]))
    raise GeneratorError(f"unknown family {family!r}")


def shape_values(shape: dict[str, Any], z: np.ndarray) -> np.ndarray:
    """Standardized family score of rows ``z`` (mean 0, std 1 on the rows the shape was fitted on)."""
    return (_raw_score(shape, z) - shape["score_mean"]) / shape["score_std"]


def solve_effect(
    p0: np.ndarray, score: np.ndarray, ate: float, heterogeneity: float
) -> tuple[float, float]:
    """Intercept and scale of ``delta = intercept + scale * score`` with mean(tau) = ate and std(tau) = heterogeneity * ate.

    ``tau = sigmoid(logit p0 + delta) - p0``. For a fixed scale the mean of tau grows with the intercept, which is solved
    by root finding. The std grows with the scale from zero; the scale is bracketed by doubling and then solved.
    """
    base_logit = logit(p0)
    target_std = heterogeneity * ate

    def intercept_for(scale: float) -> float:
        def gap(intercept: float) -> float:
            return float(np.mean(expit(base_logit + intercept + scale * score) - p0)) - ate

        return float(brentq(gap, -INTERCEPT_BOUND, INTERCEPT_BOUND, xtol=SOLVER_XTOL))

    def std_for(scale: float) -> float:
        intercept = intercept_for(scale)
        return float(np.std(expit(base_logit + intercept + scale * score) - p0))

    upper = SCALE_START
    while std_for(upper) < target_std:
        upper *= 2.0
        if upper > SCALE_LIMIT:
            raise GeneratorError(f"std(tau) = {target_std:.4f} is not reachable at ATE {ate:.4f} on these rows")
    scale = float(brentq(lambda value: std_for(value) - target_std, 0.0, upper, xtol=SOLVER_XTOL))
    return intercept_for(scale), scale


# --- scenarios ------------------------------------------------------------------------------------------------------


@dataclass(frozen=True)
class Scenario:
    """Everything of a cell that does not depend on the outcome seed. ``frame`` has no Y1 yet."""

    cell: Cell
    frame: pd.DataFrame
    effect: dict[str, Any]  # shape, intercept, scale and the achieved targets (JSON-able)


def scenario_name(cell: Cell, config: GeneratorConfig) -> str:
    return PRODUCT_SCENARIO if cell == config.product else cell.cell_id


def build_scenario(base: GeneratorBase, config: GeneratorConfig, cell: Cell) -> Scenario:
    """Subsample customers, fit and solve the effect, assign arms. Deterministic from the config and the cell."""
    seed = lambda purpose: derive_seed(config.seed_base, cell.cell_id, purpose)  # noqa: E731
    frame = base.panel
    z = base.z
    share = config.sample_levels[cell.sample]
    if share < 1.0:
        customers = np.sort(frame[CUSTOMER_COLUMN].unique())
        keep = np.random.default_rng(seed("customers")).choice(customers, size=round(share * customers.shape[0]), replace=False)
        mask = frame[CUSTOMER_COLUMN].isin(set(keep.tolist())).to_numpy()
        frame, z = frame.loc[mask].reset_index(drop=True), z[mask]
    else:
        frame = frame.copy()

    shape = fit_shape(cell.family, config.families[cell.family], z, np.random.default_rng(seed("coefficients")))
    score = shape_values(shape, z)
    p0 = frame[P0_COLUMN].to_numpy(dtype=float)
    target_het = config.heterogeneity_levels[cell.heterogeneity]
    intercept, scale = solve_effect(p0, score, cell.ate, target_het)
    delta = intercept + scale * score
    p1 = expit(logit(p0) + delta)
    tau = p1 - p0
    frame[DELTA_COLUMN], frame[P1_COLUMN], frame[TAU_COLUMN] = delta, p1, tau

    bps = round(cell.control_share * BPS_PER_UNIT)
    assignment = f"{ASSIGNMENT_SEED_PREFIX}-{cell.cell_id}"
    frame[ARM_COLUMN] = [
        ARM_CONTROL if assign_arm(f"{assignment}-{moment:%Y-%m-%d}", contact, bps) == ARM_HOLDOUT else ARM_TREATED
        for contact, moment in zip(frame[CONTACT_COLUMN], frame[SNAPSHOT_COLUMN], strict=True)
    ]
    effect = {
        "scenario": scenario_name(cell, config),
        "cell_id": cell.cell_id,
        "shape": shape,
        "intercept": intercept,
        "scale": scale,
        "target_ate": cell.ate,
        "target_heterogeneity": target_het,
        "achieved": achieved_targets(tau, cell.ate, target_het),
        "control_bps": bps,
        "rows": int(len(frame)),
        "customers": int(frame[CUSTOMER_COLUMN].nunique()),
    }
    return Scenario(cell=cell, frame=frame, effect=effect)


def achieved_targets(tau: np.ndarray, ate: float, heterogeneity: float) -> dict[str, float]:
    mean, spread = float(np.mean(tau)), float(np.std(tau))
    return {
        "ate": mean,
        "ate_error": mean - ate,
        "tau_std": spread,
        "heterogeneity": spread / ate,
        "heterogeneity_relative_error": (spread / ate - heterogeneity) / heterogeneity,
        "negative_share": float(np.mean(tau < 0.0)),
        "tau_min": float(np.min(tau)),
        "tau_max": float(np.max(tau)),
    }


def couple_outcomes(y0: np.ndarray, p0: np.ndarray, p1: np.ndarray, draws: np.ndarray) -> np.ndarray:
    """Y1 coupled to the real Y0 (see the module docstring). ``draws`` are uniform in [0, 1)."""
    gain = (p1 - p0) / (1.0 - p0)
    keep = p1 / p0
    positive = np.where(y0 == 1, 1, (draws < gain).astype(int))
    negative = np.where(y0 == 0, 0, (draws < keep).astype(int))
    return np.where(p1 >= p0, positive, negative).astype(int)


def with_outcomes(scenario: Scenario, outcome_seed: int) -> pd.DataFrame:
    """A copy of the scenario rows with ``y1`` and the observed ``outcome`` for one outcome seed."""
    frame = scenario.frame.copy()
    draws = np.random.default_rng(outcome_seed).random(len(frame))
    frame[Y1_COLUMN] = couple_outcomes(
        frame[BASELINE_OUTCOME_COLUMN].to_numpy(dtype=int),
        frame[P0_COLUMN].to_numpy(dtype=float),
        frame[P1_COLUMN].to_numpy(dtype=float),
        draws,
    )
    frame[OUTCOME_COLUMN] = np.where(
        frame[ARM_COLUMN] == ARM_TREATED, frame[Y1_COLUMN], frame[BASELINE_OUTCOME_COLUMN]
    ).astype(int)
    return frame


def true_segments(tau: np.ndarray, p0: np.ndarray, labels: TrueLabels) -> np.ndarray:
    """True product labels of rows from the true effect and the baseline (see the generator config)."""
    out = np.full(tau.shape, "lost_cause", dtype=object)
    out[p0 >= labels.sure_thing_p0_at_least] = "sure_thing"
    out[tau >= labels.persuadable_tau_at_least] = "persuadable"
    out[tau <= labels.do_not_disturb_tau_at_most] = "do_not_disturb"
    return out


def check_scenario(scenario: Scenario, config: GeneratorConfig) -> dict[str, Any]:
    """Achieved targets of a built scenario with a pass flag against the configured tolerances."""
    achieved = scenario.effect["achieved"]
    return {
        **achieved,
        "ate_met": abs(achieved["ate_error"]) <= config.ate_tolerance,
        "heterogeneity_met": abs(achieved["heterogeneity_relative_error"]) <= config.heterogeneity_tolerance,
    }
