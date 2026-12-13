"""Hyperparameter tuning of the uplift learners on a replicate of the crm_uplift generator.

The replicate has the same generator config with another seed base and another outcome seed, both declared in
``configs/crm_uplift_tuning.yaml``. The seed base redraws the effect coefficients and the customer subsamples; the outcome
seed redraws the treated outcomes. The real Y0, the arm assignment of every cell and the customers of full-sample cells are
the same as in the evaluation cells, so the replicate is not independent of the benchmark data. The product cell is also
the mixed_sign representative: it is built twice and counts twice in the tuning mean. Tuning runs over the product scenario
and one representative scenario per effect family, for a few repeats. In every repeat the customers are split into a
fitting part, an early-stopping part and a criterion part; the criterion part is used only to compare candidates.

Criteria use observed outcomes only, never the true effect:
- outcome components (s, t, x_outcome, dr_outcome): pooled log loss of the arm model that matches each row's arm;
- effect components (x_effect, dr_effect): mean squared error of the effect model against the imputed effect (X) or the
  doubly robust pseudo-outcome (DR), both built from observed outcomes and the arm models fit on the fitting part.

Candidates are the shared settings (the empty override) plus ``search.candidates`` draws from the search space, drawn with a
seeded generator. Components are tuned in dependency order: the outcome components first, then the effect components with
the chosen outcome settings fixed. The first candidate with the lowest mean criterion wins ties.

The result is written once to ``configs/crm_uplift_tuned_params.yaml``. Its hash goes into the procedure hash of the
benchmark and the product training. The tuning config and the generator config are hashed and recorded in the test-access
log before the first fit; a changed config is refused, and a rerun of the same config needs ``--reproduce`` and must
reproduce the frozen file byte for byte.

Run from ml/:
    uv run --directory ml --group train python -m parley_ml.uplift.tuning --config configs/crm_uplift_tuning.yaml
"""

from __future__ import annotations

import argparse
import hashlib
import time
from dataclasses import dataclass, replace
from pathlib import Path
from typing import Any, Final

import numpy as np
import pandas as pd
import yaml

from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.crm_generator import (
    Cell,
    GeneratorConfig,
    build_scenario,
    load_generator_config,
    load_or_build_base,
    with_outcomes,
)
from parley_ml.uplift.crm_panel import CUSTOMER_COLUMN
from parley_ml.uplift.crm_protocol import booster_settings, split_arrays
from parley_ml.uplift.data import SplitArrays
from parley_ml.uplift.learners import (
    COMPONENT_DR_EFFECT,
    COMPONENT_DR_OUTCOME,
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_EFFECT,
    COMPONENT_X_OUTCOME,
    COMPONENTS,
    TUNABLE_PARAMS,
    BoosterSettings,
    DRLearner,
    SLearner,
    TLearner,
    XLearner,
    dr_pseudo_outcome,
)
from parley_ml.uplift.test_access import AccessLogError, append_attempt, check_access, hash_files, update_attempt
from parley_ml.uplift.tuned_params import tuned_params_text

COMPONENT_ORDER: Final[tuple[str, ...]] = (
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_OUTCOME,
    COMPONENT_DR_OUTCOME,
    COMPONENT_X_EFFECT,
    COMPONENT_DR_EFFECT,
)
OUTCOME: Final = "conversion"
LOG_PREFIX: Final = "[crm_uplift tuning]"
PROBABILITY_FLOOR: Final = 1e-12
PURPOSE: Final = "tuning"
MODE_FIT: Final = "fit"
MODE_REPRODUCE: Final = "reproduce"


@dataclass(frozen=True)
class TuningScenario:
    name: str
    cell: Cell


@dataclass(frozen=True)
class TuningSettings:
    root: Path
    config_path: Path
    generator: GeneratorConfig  # the replicate: same config, the declared coefficient seed
    outcome_seed: int
    repeats: int
    repeat_stride: int
    split_seed: int
    stop_share: float
    criterion_share: float
    shared_params: dict[str, Any]
    regression: dict[str, Any]
    early_stopping_rounds: int
    max_rounds: int
    model_seed: int
    nthread: int
    internal_folds: int
    candidates: int
    search_seed: int
    space: dict[str, tuple[Any, ...]]
    scenarios: tuple[TuningScenario, ...]
    tuned_path: Path
    test_access: Path
    log_path: Path
    config_sha256: str


@dataclass(frozen=True)
class TuningSlice:
    """One (scenario, repeat): the fitting, early-stopping and criterion rows, and the booster settings of the repeat."""

    scenario: str
    fit: SplitArrays
    stop: SplitArrays
    criterion: SplitArrays
    booster: BoosterSettings


def log(settings: TuningSettings | None, message: str) -> None:
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')} {LOG_PREFIX} {message}"
    print(line, flush=True)
    if settings is not None:
        settings.log_path.parent.mkdir(parents=True, exist_ok=True)
        with settings.log_path.open("a", encoding="utf-8", newline="\n") as handle:
            handle.write(line + "\n")


def _scenarios(raw: dict[str, Any], generator: GeneratorConfig) -> tuple[TuningScenario, ...]:
    scenarios = []
    if raw.get("product", True):
        scenarios.append(TuningScenario("product", generator.product))
    representative = raw["representative"]
    heterogeneity = str(representative["heterogeneity"])
    sample = str(representative["sample"])
    if heterogeneity not in generator.heterogeneity_levels or sample not in generator.sample_levels:
        raise ValueError("tuning representative heterogeneity and sample must be levels of the generator config")
    for family in raw["families"]:
        family = str(family)
        if family not in generator.families:
            raise ValueError(f"tuning family {family!r} is not a configured family of the generator")
        cell = Cell(family, float(representative["ate"]), heterogeneity, float(representative["control_share"]), sample)
        scenarios.append(TuningScenario(family, cell))
    return tuple(scenarios)


def load_tuning_settings(config_path: Path, root: Path = ML_ROOT) -> TuningSettings:
    raw = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    generator_path = root / str(raw["generator_config"])
    generator = load_generator_config(generator_path, root)
    replicate = raw["replicate"]
    generator = replace(generator, seed_base=int(replicate["seed_base"]))
    split, learners, search, output = raw["split"], raw["learners"], raw["search"], raw["output"]
    stop_share, criterion_share = float(split["stop_share"]), float(split["criterion_share"])
    if not (0.0 < stop_share and 0.0 < criterion_share and stop_share + criterion_share < 1.0):
        raise ValueError("split shares must be positive and leave customers for fitting")
    space = {str(key): tuple(values) for key, values in search["space"].items()}
    unknown = sorted(set(space) - set(TUNABLE_PARAMS))
    if unknown or not space or any(not values for values in space.values()):
        raise ValueError(f"search.space must list non-empty value lists of {list(TUNABLE_PARAMS)}")
    candidates = int(search["candidates"])
    if candidates < 1:
        raise ValueError("search.candidates must be at least 1")
    return TuningSettings(
        root=root,
        config_path=config_path,
        generator=generator,
        outcome_seed=int(replicate["outcome_seed"]),
        repeats=int(raw["repeats"]),
        repeat_stride=int(raw["repeat_stride"]),
        split_seed=int(split["seed"]),
        stop_share=stop_share,
        criterion_share=criterion_share,
        shared_params=dict(learners["xgboost"]),
        regression=dict(learners["regression"]),
        early_stopping_rounds=int(learners["early_stopping_rounds"]),
        max_rounds=int(learners["max_rounds"]),
        model_seed=int(learners["seed"]),
        nthread=int(learners["nthread"]),
        internal_folds=int(learners["internal_folds"]),
        candidates=candidates,
        search_seed=int(search["seed"]),
        space=space,
        scenarios=_scenarios(raw["scenarios"], generator),
        tuned_path=root / str(output["tuned_params"]),
        test_access=root / str(output["test_access"]),
        log_path=root / str(output["log"]),
        config_sha256=hash_files(config_path, generator_path),
    )


def sample_candidates(space: dict[str, tuple[Any, ...]], count: int, seed: int) -> list[dict[str, Any]]:
    """The shared settings (the empty override) followed by ``count`` seeded draws from the search space."""
    rng = np.random.default_rng(seed)
    candidates: list[dict[str, Any]] = [{}]
    for _ in range(count):
        candidates.append({key: values[int(rng.integers(len(values)))] for key, values in space.items()})
    return candidates


def split_customers(
    customers: np.ndarray, stop_share: float, criterion_share: float, seed: int
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """(fit, stop, criterion) customers from a seeded permutation of the unique customers."""
    unique = np.unique(customers)
    order = np.random.default_rng(seed).permutation(unique.shape[0])
    criterion_count = round(criterion_share * unique.shape[0])
    stop_count = round(stop_share * unique.shape[0])
    criterion = unique[order[:criterion_count]]
    stop = unique[order[criterion_count : criterion_count + stop_count]]
    fit = unique[order[criterion_count + stop_count :]]
    if fit.shape[0] == 0 or stop.shape[0] == 0 or criterion.shape[0] == 0:
        raise ValueError("the tuning split leaves an empty part; use more customers or smaller shares")
    return fit, stop, criterion


def build_slices(settings: TuningSettings) -> list[TuningSlice]:
    """Every (scenario, repeat) of the tuning, built from the replicate generator. Nothing here reads a true effect into a
    criterion: the true effect column stays in the frame but no criterion uses it."""
    base = load_or_build_base(settings.generator)
    slices: list[TuningSlice] = []
    for scenario in settings.scenarios:
        built = build_scenario(base, settings.generator, scenario.cell)
        for repeat in range(settings.repeats):
            shift = repeat * settings.repeat_stride
            frame = with_outcomes(built, settings.outcome_seed + shift)
            fit, stop, criterion = split_customers(
                frame[CUSTOMER_COLUMN].to_numpy(),
                settings.stop_share,
                settings.criterion_share,
                settings.split_seed + shift,
            )
            rows = {
                name: frame.loc[np.isin(frame[CUSTOMER_COLUMN].to_numpy(), customers)]
                for name, customers in (("fit", fit), ("stop", stop), ("criterion", criterion))
            }
            booster = booster_settings(
                settings.shared_params,
                settings.model_seed + shift,
                settings.nthread,
                settings.early_stopping_rounds,
                settings.max_rounds,
                settings.regression,
            )
            slices.append(
                TuningSlice(
                    scenario=scenario.name,
                    fit=split_arrays(rows["fit"], "fit"),
                    stop=split_arrays(rows["stop"], "stop"),
                    criterion=split_arrays(rows["criterion"], "criterion"),
                    booster=booster,
                )
            )
    return slices


def pooled_logloss(observed: np.ndarray, probability: np.ndarray) -> float:
    clipped = np.clip(np.asarray(probability, dtype=np.float64), PROBABILITY_FLOOR, 1.0 - PROBABILITY_FLOOR)
    labels = np.asarray(observed, dtype=np.float64)
    return float(-np.mean(labels * np.log(clipped) + (1.0 - labels) * np.log(1.0 - clipped)))


def arm_logloss(
    learner: SLearner | TLearner | XLearner | DRLearner, criterion: SplitArrays, outcome: str = OUTCOME
) -> float:
    """Log loss of the arm model that matches each criterion row's observed arm."""
    p_treated, p_control = learner.predict_arms(criterion.features)
    predicted = np.where(criterion.treatment == 1, p_treated, p_control)
    return pooled_logloss(criterion.outcome(outcome), predicted)


def imputed_effect_mse(learner: XLearner, criterion: SplitArrays, outcome: str = OUTCOME) -> float:
    """Mean squared error of tau1 (treated rows) and tau0 (control rows) against the imputed effects of the criterion rows."""
    tau_treated, tau_control = learner.effects(criterion.features)
    mu_treated, mu_control = learner.predict_arms(criterion.features)
    observed = criterion.outcome(outcome).astype(np.float64)
    treated = criterion.treatment == 1
    predicted = np.where(treated, tau_treated, tau_control)
    imputed = np.where(treated, observed - mu_control, mu_treated - observed)
    return float(np.mean((predicted - imputed) ** 2))


def pseudo_outcome_mse(learner: DRLearner, criterion: SplitArrays, outcome: str = OUTCOME) -> float:
    """Mean squared error of the effect regressor against the doubly robust pseudo-outcome of the criterion rows."""
    mu_treated, mu_control = learner.predict_arms(criterion.features)
    if learner.treated_share is None:
        raise RuntimeError("the DR-learner has not been fitted")
    pseudo = dr_pseudo_outcome(
        criterion.outcome(outcome).astype(np.float64), criterion.treatment, mu_treated, mu_control, learner.treated_share
    )
    return float(np.mean((learner.score(criterion.features) - pseudo) ** 2))


def component_criterion(
    component: str,
    params: dict[str, Any],
    item: TuningSlice,
    chosen: dict[str, dict[str, Any]],
    settings: TuningSettings,
) -> float:
    """The criterion of one component under one candidate, on one (scenario, repeat). Lower is better."""
    fit, stop, criterion, booster = item.fit, item.stop, item.criterion, item.booster
    if component == COMPONENT_S:
        learner: SLearner | TLearner | XLearner | DRLearner = SLearner({COMPONENT_S: params})
        learner.fit(fit, stop, OUTCOME, booster)
        return arm_logloss(learner, criterion)
    if component == COMPONENT_T:
        learner = TLearner({COMPONENT_T: params})
        learner.fit(fit, stop, OUTCOME, booster)
        return arm_logloss(learner, criterion)
    if component == COMPONENT_X_OUTCOME:
        x_learner = XLearner({COMPONENT_X_OUTCOME: params})
        x_learner.fit(fit, stop, OUTCOME, booster)
        return arm_logloss(x_learner, criterion)
    if component == COMPONENT_DR_OUTCOME:
        dr_learner = DRLearner({COMPONENT_DR_OUTCOME: params}, settings.internal_folds)
        dr_learner.fit(fit, stop, OUTCOME, booster)
        return arm_logloss(dr_learner, criterion)
    if component == COMPONENT_X_EFFECT:
        x_effect = XLearner({COMPONENT_X_OUTCOME: chosen[COMPONENT_X_OUTCOME], COMPONENT_X_EFFECT: params})
        x_effect.fit(fit, stop, OUTCOME, booster)
        return imputed_effect_mse(x_effect, criterion)
    if component == COMPONENT_DR_EFFECT:
        dr_effect = DRLearner(
            {COMPONENT_DR_OUTCOME: chosen[COMPONENT_DR_OUTCOME], COMPONENT_DR_EFFECT: params}, settings.internal_folds
        )
        dr_effect.fit(fit, stop, OUTCOME, booster)
        return pseudo_outcome_mse(dr_effect, criterion)
    raise ValueError(f"unknown component {component!r}")


def tune(
    settings: TuningSettings, slices: list[TuningSlice]
) -> tuple[dict[str, dict[str, Any]], dict[str, dict[str, float | int]]]:
    """The chosen overrides per component and a summary of the criteria (chosen against shared settings)."""
    candidates = sample_candidates(settings.space, settings.candidates, settings.search_seed)
    chosen: dict[str, dict[str, Any]] = {}
    summary: dict[str, dict[str, float | int]] = {}
    for component in COMPONENT_ORDER:
        scores: list[float] = []
        for index, candidate in enumerate(candidates):
            values = [component_criterion(component, candidate, item, chosen, settings) for item in slices]
            score = float(np.mean(values))
            scores.append(score if np.isfinite(score) else float("inf"))
            log(settings, f"{component} candidate {index} criterion={scores[-1]:.6f} params={candidate}")
        best = int(np.argmin(scores))  # the first minimum wins ties
        chosen[component] = dict(candidates[best])
        summary[component] = {
            "chosen_candidate": best,
            "criterion": scores[best],
            "shared_criterion": scores[0],
            "candidates": len(candidates),
        }
    return chosen, summary


def run(config_path: Path, root: Path = ML_ROOT, reproduce: bool = False, reason: str | None = None) -> dict[str, Any]:
    settings = load_tuning_settings(config_path, root)
    check_access(settings.test_access, settings.config_sha256, reproduce)
    if settings.tuned_path.exists() and not reproduce:
        raise AccessLogError(f"{settings.tuned_path} exists; rerun with --reproduce to check that it is reproduced")
    attempt = append_attempt(
        settings.test_access,
        {
            "mode": MODE_REPRODUCE if reproduce else MODE_FIT,
            "purpose": PURPOSE,
            "config_sha256": settings.config_sha256,
            "opened_test_split": False,
        },
        reason=reason,
    )
    log(settings, f"config {settings.config_sha256[:12]} scenarios={[item.name for item in settings.scenarios]}")
    slices = build_slices(settings)
    chosen, summary = tune(settings, slices)
    text = tuned_params_text(chosen, settings.config_sha256)
    if settings.tuned_path.exists():
        if settings.tuned_path.read_text(encoding="utf-8") != text:
            raise AccessLogError(f"the tuning did not reproduce {settings.tuned_path} byte for byte")
        log(settings, f"reproduced {settings.tuned_path}")
    else:
        settings.tuned_path.parent.mkdir(parents=True, exist_ok=True)
        settings.tuned_path.write_text(text, encoding="utf-8", newline="\n")
        log(settings, f"wrote {settings.tuned_path}")
    digest = hashlib.sha256(text.encode("utf-8")).hexdigest()
    update_attempt(
        settings.test_access,
        attempt,
        {"outcome": "completed", "tuned_params": str(settings.tuned_path.name), "tuned_params_sha256": digest},
    )
    return {"tuned_path": settings.tuned_path, "components": chosen, "criteria": summary}


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Tune the uplift learners on the crm_uplift generator replicate.")
    parser.add_argument("--config", required=True, type=Path, help="Path to crm_uplift_tuning.yaml")
    parser.add_argument("--reproduce", action="store_true", help="Rerun under the same config and check the frozen file")
    parser.add_argument("--reason", default=None, help="Reason recorded with this attempt in the test-access log")
    args = parser.parse_args(argv)
    config = args.config if args.config.is_absolute() else ML_ROOT / args.config
    run(config, reproduce=args.reproduce, reason=args.reason)


if __name__ == "__main__":
    main()
