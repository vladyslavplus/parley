"""Uplift learners on XGBoost, early-stopped on the validation split.

Response, S-learner and T-learner (causalml-compatible layouts: the S-learner prepends the treatment flag as the first
feature, the T-learner fits one outcome model per arm), plus X-learner, DR-learner, an ensemble of S/T/X/DR, and isotonic
calibration of the S/T arm probabilities. causalml's meta-learners fit ``learner.fit(X, y)`` with no validation set, so
early stopping cannot be passed through them; the learners here use the native XGBoost API.

Every learner has ``fit(train, val, outcome, settings) -> rounds``, ``predict_arms(features) -> (p1, p0)`` and
``score(features) -> uplift``. Tuned hyperparameters reach a learner as per-component overrides on the shared settings
(component names in ``COMPONENTS``); with no overrides the booster settings are the shared ones unchanged.
"""

from __future__ import annotations

from collections.abc import Callable, Mapping
from dataclasses import dataclass, field, replace
from typing import Any, Final

import numpy as np
import xgboost as xgb

from parley_ml.serving.artifacts import (
    UPLIFT_CONTROL_FILE,
    UPLIFT_DR_EFFECT_FILE,
    UPLIFT_DR_MU_CONTROL_FILE,
    UPLIFT_DR_MU_TREATED_FILE,
    UPLIFT_LEARNER_DR,
    UPLIFT_LEARNER_ENSEMBLE,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_S_ISOTONIC,
    UPLIFT_LEARNER_T,
    UPLIFT_LEARNER_T_ISOTONIC,
    UPLIFT_LEARNER_X,
    UPLIFT_LEARNERS,
    UPLIFT_MODEL_FILE,
    UPLIFT_TREATED_FILE,
    UPLIFT_X_MU_CONTROL_FILE,
    UPLIFT_X_MU_TREATED_FILE,
    UPLIFT_X_TAU_CONTROL_FILE,
    UPLIFT_X_TAU_TREATED_FILE,
)
from parley_ml.serving.scoring import s_layout
from parley_ml.uplift.calibration import IsotonicTable, fit_isotonic
from parley_ml.uplift.data import SplitArrays

FAMILY_RESPONSE: Final = "response"
FAMILY_S: Final = "s"
FAMILY_T: Final = "t"
FAMILY_X: Final = "x"
FAMILY_DR: Final = "dr"
FAMILY_ENSEMBLE: Final = "ensemble"
_NATIVE_ONLY_KEYS: Final = ("max_bin",)
PREDICT_CHUNK_ROWS: Final = 2_000_000

# Component names: the tuned overrides of a learner are keyed by these, and each learner reads only its own.
COMPONENT_RESPONSE: Final = "response"
COMPONENT_S: Final = "s"
COMPONENT_T: Final = "t"
COMPONENT_X_OUTCOME: Final = "x_outcome"
COMPONENT_X_EFFECT: Final = "x_effect"
COMPONENT_DR_OUTCOME: Final = "dr_outcome"
COMPONENT_DR_EFFECT: Final = "dr_effect"
# The components of the uplift learners. The response model is tuned as a component too, but it is not an uplift learner, so it
# stays out of this tuple (the frozen tuned-parameters file of the crm_uplift product carries exactly these six).
COMPONENTS: Final[tuple[str, ...]] = (
    COMPONENT_S,
    COMPONENT_T,
    COMPONENT_X_OUTCOME,
    COMPONENT_X_EFFECT,
    COMPONENT_DR_OUTCOME,
    COMPONENT_DR_EFFECT,
)
# The hyperparameters the tuning searches. Rounds come from early stopping, not from the search.
TUNABLE_PARAMS: Final[tuple[str, ...]] = (
    "max_depth",
    "eta",
    "min_child_weight",
    "subsample",
    "colsample_bytree",
    "lambda",
)

CALIBRATION_NONE: Final = "none"
CALIBRATION_ISOTONIC: Final = "isotonic"
CALIBRATIONS: Final[tuple[str, ...]] = (CALIBRATION_NONE, CALIBRATION_ISOTONIC)
# Isotonic calibration of the arm probabilities only changes an S/T uplift (p1 - p0). X and DR take their uplift from
# their effect models, so calibrating their arms would change nothing and is refused.
CALIBRATABLE_LEARNERS: Final[tuple[str, ...]] = (UPLIFT_LEARNER_S, UPLIFT_LEARNER_T)

# Booster key (a learner's ``models`` key and ``rounds`` key) to the artifact file that stores it.
BOOSTER_FILE_BY_KEY: Final[dict[str, str]] = {
    "s": UPLIFT_MODEL_FILE,
    "treated": UPLIFT_TREATED_FILE,
    "control": UPLIFT_CONTROL_FILE,
    "x_mu_treated": UPLIFT_X_MU_TREATED_FILE,
    "x_mu_control": UPLIFT_X_MU_CONTROL_FILE,
    "x_tau_treated": UPLIFT_X_TAU_TREATED_FILE,
    "x_tau_control": UPLIFT_X_TAU_CONTROL_FILE,
    "dr_mu_treated": UPLIFT_DR_MU_TREATED_FILE,
    "dr_mu_control": UPLIFT_DR_MU_CONTROL_FILE,
    "dr_effect": UPLIFT_DR_EFFECT_FILE,
}
_X_MU_TREATED: Final = "x_mu_treated"
_X_MU_CONTROL: Final = "x_mu_control"
_X_TAU_TREATED: Final = "x_tau_treated"
_X_TAU_CONTROL: Final = "x_tau_control"
_DR_MU_TREATED: Final = "dr_mu_treated"
_DR_MU_CONTROL: Final = "dr_mu_control"
_DR_EFFECT: Final = "dr_effect"

Overrides = Mapping[str, Mapping[str, Any]]


@dataclass(frozen=True)
class BoosterSettings:
    """Native XGBoost parameters plus the boosting budget. ``early_stopping_rounds=None`` means exactly ``max_rounds``.

    ``regression`` holds the objective and metric of the regressors (the X and DR effect models); it is None when the
    settings are for classifiers only.
    """

    params: dict[str, Any]
    early_stopping_rounds: int | None
    max_rounds: int
    regression: Mapping[str, Any] | None = None

    @property
    def max_bin(self) -> int:
        return int(self.params["max_bin"])


@dataclass(frozen=True)
class FittedBooster:
    booster: xgb.Booster
    rounds: int  # boosting rounds kept: best iteration + 1, or every round when early stopping is off
    hit_max_rounds: bool = False  # early stopping did not end the fit before max_rounds: the round cap set the rounds

    def predict(self, features: np.ndarray) -> np.ndarray:
        """Predictions of the kept rounds, in row chunks so a large matrix never becomes one DMatrix copy."""
        parts = [
            self.booster.predict(xgb.DMatrix(features[start : start + PREDICT_CHUNK_ROWS]), iteration_range=(0, self.rounds))
            for start in range(0, features.shape[0], PREDICT_CHUNK_ROWS)
        ]
        return np.concatenate(parts) if parts else np.empty(0, dtype=np.float32)


def fit_booster(
    features: np.ndarray,
    labels: np.ndarray,
    val_features: np.ndarray | None,
    val_labels: np.ndarray | None,
    settings: BoosterSettings,
) -> FittedBooster:
    train_params = {key: value for key, value in settings.params.items() if key not in _NATIVE_ONLY_KEYS}
    dtrain = xgb.QuantileDMatrix(features, label=labels, max_bin=settings.max_bin)
    evals: list[tuple[xgb.DMatrix, str]] = []
    early = settings.early_stopping_rounds
    if early is not None:
        if val_features is None or val_labels is None:
            raise ValueError("Early stopping needs validation rows")
        dval = xgb.QuantileDMatrix(val_features, label=val_labels, ref=dtrain)
        evals = [(dval, "validation")]
    booster = xgb.train(
        train_params,
        dtrain,
        num_boost_round=settings.max_rounds,
        evals=evals,
        early_stopping_rounds=early,
        verbose_eval=False,
    )
    best = booster.attr("best_iteration")
    rounds = int(best) + 1 if best is not None else booster.num_boosted_rounds()
    # Early stopping keeps the rounds it trained: the cap was reached when every allowed round was built, whether or not the
    # kept rounds (best iteration + 1) are fewer than the cap.
    hit = early is not None and booster.num_boosted_rounds() >= settings.max_rounds
    return FittedBooster(booster=booster, rounds=rounds, hit_max_rounds=hit)


def _component(settings: BoosterSettings, overrides: Overrides, component: str, regression: bool = False) -> BoosterSettings:
    """Shared settings with the component's tuned overrides applied; regressors take the regression objective and metric."""
    params = dict(settings.params)
    params.update(overrides.get(component, {}))
    if regression:
        if settings.regression is None:
            raise ValueError("regression learners need the learners.regression settings (objective and metric)")
        params.update(settings.regression)
    return replace(settings, params=params)


def fit_arm_models(
    features: np.ndarray,
    treatment: np.ndarray,
    outcome: np.ndarray,
    val: SplitArrays,
    val_outcome: np.ndarray,
    settings: BoosterSettings,
) -> tuple[FittedBooster, FittedBooster]:
    """Outcome boosters of the treated arm and of the control arm, early-stopped on the matching validation rows."""
    treated, control = treatment == 1, treatment == 0
    val_treated, val_control = val.treatment == 1, val.treatment == 0
    treated_model = fit_booster(
        features[treated], outcome[treated], val.features[val_treated], val_outcome[val_treated], settings
    )
    control_model = fit_booster(
        features[control], outcome[control], val.features[val_control], val_outcome[val_control], settings
    )
    return treated_model, control_model


def internal_fold_ids(customers: np.ndarray | None, folds: int, seed: int) -> np.ndarray:
    """Fold id of every row. Customers (not rows) are dealt into ``folds`` folds, so one customer's rows share a fold."""
    if customers is None:
        raise ValueError("cross-fitting needs the customer of every row")
    unique, inverse = np.unique(np.asarray(customers), return_inverse=True)
    if unique.shape[0] < folds:
        raise ValueError(f"cross-fitting into {folds} folds needs at least {folds} customers")
    order = np.random.default_rng(seed).permutation(unique.shape[0])
    fold_of_customer = np.empty(unique.shape[0], dtype=np.int64)
    fold_of_customer[order] = np.arange(unique.shape[0]) % folds
    return fold_of_customer[np.asarray(inverse).reshape(-1)]


ArmPredictor = Callable[[np.ndarray], tuple[np.ndarray, np.ndarray]]


def cross_fitted_arm_predictions(
    split: SplitArrays, folds: int, seed: int, fit_arms: Callable[[np.ndarray], ArmPredictor]
) -> tuple[np.ndarray, np.ndarray]:
    """(mu1, mu0) of every row of ``split``, each predicted by arm models that never saw the row's customer.

    ``fit_arms(row_indices)`` fits the arm models on the given rows only and returns their predictor. The rows of the held
    fold are never among those indices, so no row is scored by a model fit on itself.
    """
    fold_of_row = internal_fold_ids(split.customers, folds, seed)
    mu1 = np.zeros(split.rows)
    mu0 = np.zeros(split.rows)
    for fold in range(folds):
        held = fold_of_row == fold
        if not np.any(held):
            continue
        predictor = fit_arms(np.flatnonzero(~held))
        mu1[held], mu0[held] = predictor(split.features[held])
    return mu1, mu0


def dr_pseudo_outcome(outcome: np.ndarray, treatment: np.ndarray, mu1: np.ndarray, mu0: np.ndarray, propensity: float) -> np.ndarray:
    """Doubly robust pseudo-outcome with a known constant propensity (randomized assignment)."""
    treated = treatment.astype(np.float64)
    return mu1 - mu0 + treated * (outcome - mu1) / propensity - (1.0 - treated) * (outcome - mu0) / (1.0 - propensity)


class ResponseLearner:
    """P(outcome | x), trained on treated rows only. Ranks by response, not by uplift.

    It is the reference of the comparisons, not an uplift model: its score is the response probability, and both arms
    carry that same probability, so the policy-value terms have a valid (if uninformative) baseline.
    """

    family: Final = FAMILY_RESPONSE

    def __init__(self, overrides: Overrides | None = None) -> None:
        self.overrides: dict[str, Mapping[str, Any]] = dict(overrides or {})
        self.models: dict[str, FittedBooster] = {}

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        treated = train.treatment == 1
        treated_val = val.treatment == 1
        self.models["response"] = fit_booster(
            train.features[treated],
            train.outcome(outcome)[treated],
            val.features[treated_val],
            val.outcome(outcome)[treated_val],
            _component(settings, self.overrides, COMPONENT_RESPONSE),
        )
        return {"response": self.models["response"].rounds}

    def score(self, features: np.ndarray) -> np.ndarray:
        return self.models["response"].predict(features)

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        probability = self.score(features)
        return probability, probability


class SLearner:
    """One model over all rows with the treatment flag as feature 0. Uplift = P(1, x) - P(0, x)."""

    family: Final = FAMILY_S

    def __init__(self, overrides: Overrides | None = None) -> None:
        self.overrides: dict[str, Mapping[str, Any]] = dict(overrides or {})
        self.models: dict[str, FittedBooster] = {}

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        self.models["s"] = fit_booster(
            s_layout(train.treatment, train.features),
            train.outcome(outcome),
            s_layout(val.treatment, val.features),
            val.outcome(outcome),
            _component(settings, self.overrides, COMPONENT_S),
        )
        return {"s": self.models["s"].rounds}

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Response probability with the treatment flag at 1 and at 0, from the one booster."""
        model = self.models["s"]
        treated = model.predict(s_layout(np.ones(features.shape[0], dtype=np.int8), features))
        control = model.predict(s_layout(np.zeros(features.shape[0], dtype=np.int8), features))
        return treated, control

    def score(self, features: np.ndarray) -> np.ndarray:
        treated, control = self.predict_arms(features)
        return treated - control


class TLearner:
    """Two models: treated rows and control rows. Uplift = m1(x) - m0(x)."""

    family: Final = FAMILY_T

    def __init__(self, overrides: Overrides | None = None) -> None:
        self.overrides: dict[str, Mapping[str, Any]] = dict(overrides or {})
        self.models: dict[str, FittedBooster] = {}

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        rounds: dict[str, int] = {}
        arm_settings = _component(settings, self.overrides, COMPONENT_T)
        for arm, name in ((1, "treated"), (0, "control")):
            rows = train.treatment == arm
            rows_val = val.treatment == arm
            self.models[name] = fit_booster(
                train.features[rows],
                train.outcome(outcome)[rows],
                val.features[rows_val],
                val.outcome(outcome)[rows_val],
                arm_settings,
            )
            rounds[name] = self.models[name].rounds
        return rounds

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Response probability from the treated-arm booster and from the control-arm booster."""
        return self.models["treated"].predict(features), self.models["control"].predict(features)

    def score(self, features: np.ndarray) -> np.ndarray:
        treated, control = self.predict_arms(features)
        return treated - control


class XLearner:
    """X-learner (Künzel et al. 2019): arm outcome models mu1, mu0; imputed effects; two effect regressors.

    Imputed effects: D1 = Y - mu0(x) on treated rows and D0 = mu1(x) - Y on control rows, with mu fitted in-sample on the
    training part (the form of the original method). tau1 is regressed on D1 and tau0 on D0. The uplift combines them with
    the treated share ``e`` of the training rows as weight: ``e * tau0(x) + (1 - e) * tau1(x)``. Assignment is randomized,
    so the propensity is that constant share, not a model.
    """

    family: Final = FAMILY_X

    def __init__(self, overrides: Overrides | None = None) -> None:
        self.overrides: dict[str, Mapping[str, Any]] = dict(overrides or {})
        self.models: dict[str, FittedBooster] = {}
        self.treated_share: float | None = None

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        outcome_settings = _component(settings, self.overrides, COMPONENT_X_OUTCOME)
        effect_settings = _component(settings, self.overrides, COMPONENT_X_EFFECT, regression=True)
        y_train = train.outcome(outcome).astype(np.float64)
        y_val = val.outcome(outcome).astype(np.float64)
        treated_model, control_model = fit_arm_models(
            train.features, train.treatment, y_train, val, y_val, outcome_settings
        )
        self.models[_X_MU_TREATED] = treated_model
        self.models[_X_MU_CONTROL] = control_model
        mu1_train, mu0_train = self._mu(train.features)
        mu1_val, mu0_val = self._mu(val.features)
        t_train, t_val = train.treatment == 1, val.treatment == 1
        c_train, c_val = ~t_train, ~t_val
        self.models[_X_TAU_TREATED] = fit_booster(
            train.features[t_train],
            y_train[t_train] - mu0_train[t_train],
            val.features[t_val],
            y_val[t_val] - mu0_val[t_val],
            effect_settings,
        )
        self.models[_X_TAU_CONTROL] = fit_booster(
            train.features[c_train],
            mu1_train[c_train] - y_train[c_train],
            val.features[c_val],
            mu1_val[c_val] - y_val[c_val],
            effect_settings,
        )
        self.treated_share = float(np.mean(train.treatment == 1))
        return {key: self.models[key].rounds for key in (_X_MU_TREATED, _X_MU_CONTROL, _X_TAU_TREATED, _X_TAU_CONTROL)}

    def _mu(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        return self.models[_X_MU_TREATED].predict(features), self.models[_X_MU_CONTROL].predict(features)

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        return self._mu(features)

    def effects(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """The two effect regressors: (tau1, tau0), before the weighting by the propensity."""
        return self.models[_X_TAU_TREATED].predict(features), self.models[_X_TAU_CONTROL].predict(features)

    def score(self, features: np.ndarray) -> np.ndarray:
        if self.treated_share is None:
            raise RuntimeError("the X-learner has not been fitted")
        share = self.treated_share
        tau1, tau0 = self.effects(features)
        return share * tau0 + (1.0 - share) * tau1


class DRLearner:
    """DR-learner (Kennedy 2023): a regressor on the doubly robust pseudo-outcome.

    The arm outcome models used for the pseudo-outcome of a training row are cross-fitted: they are fit on the other
    customer folds of the training part only (``internal_folds``), so no row's pseudo-outcome uses a model fit on that row.
    The validation part is pseudo-outcome-scored with arm models fit on the whole training part. ``predict_arms`` returns
    those whole-training-part arm models; ``score`` is the effect regressor.
    """

    family: Final = FAMILY_DR

    def __init__(self, overrides: Overrides | None = None, internal_folds: int | None = None) -> None:
        if internal_folds is None or internal_folds < 2:
            raise ValueError("the DR-learner needs internal_folds >= 2 (customer-level cross-fitting)")
        self.overrides: dict[str, Mapping[str, Any]] = dict(overrides or {})
        self.internal_folds = internal_folds
        self.models: dict[str, FittedBooster] = {}
        self.treated_share: float | None = None

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        if train.customers is None:
            raise ValueError("the DR-learner cross-fits by customer and needs the customer of every training row")
        outcome_settings = _component(settings, self.overrides, COMPONENT_DR_OUTCOME)
        effect_settings = _component(settings, self.overrides, COMPONENT_DR_EFFECT, regression=True)
        share = float(np.mean(train.treatment == 1))
        if not 0.0 < share < 1.0:
            raise ValueError("the DR-learner needs both arms in the training rows")
        self.treated_share = share
        y_train = train.outcome(outcome).astype(np.float64)
        y_val = val.outcome(outcome).astype(np.float64)

        treated_model, control_model = fit_arm_models(train.features, train.treatment, y_train, val, y_val, outcome_settings)
        self.models[_DR_MU_TREATED] = treated_model
        self.models[_DR_MU_CONTROL] = control_model

        def fit_arms(rows: np.ndarray) -> ArmPredictor:
            fold_treated, fold_control = fit_arm_models(
                train.features[rows], train.treatment[rows], y_train[rows], val, y_val, outcome_settings
            )
            return lambda features: (fold_treated.predict(features), fold_control.predict(features))

        seed = int(settings.params["seed"])
        mu1_cross, mu0_cross = cross_fitted_arm_predictions(train, self.internal_folds, seed, fit_arms)
        phi_train = dr_pseudo_outcome(y_train, train.treatment, mu1_cross, mu0_cross, share)
        mu1_val, mu0_val = self._mu(val.features)
        phi_val = dr_pseudo_outcome(y_val, val.treatment, mu1_val, mu0_val, share)
        self.models[_DR_EFFECT] = fit_booster(train.features, phi_train, val.features, phi_val, effect_settings)
        return {key: self.models[key].rounds for key in (_DR_MU_TREATED, _DR_MU_CONTROL, _DR_EFFECT)}

    def _mu(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        return self.models[_DR_MU_TREATED].predict(features), self.models[_DR_MU_CONTROL].predict(features)

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        return self._mu(features)

    def score(self, features: np.ndarray) -> np.ndarray:
        return self.models[_DR_EFFECT].predict(features)


class EnsembleLearner:
    """Mean of the uplifts of S, T, X and DR fitted on the same rows; arms are the mean of the member arms.

    The mean is over values, not ranks: PEHE and the policy values need the scale of the effect, and a mean of ranks would
    throw it away. This is a deliberate deviation from the roadmap's "mean of ranks".
    """

    family: Final = FAMILY_ENSEMBLE

    def __init__(self, overrides: Overrides | None = None, internal_folds: int | None = None) -> None:
        self.members: tuple[SLearner | TLearner | XLearner | DRLearner, ...] = (
            SLearner(overrides),
            TLearner(overrides),
            XLearner(overrides),
            DRLearner(overrides, internal_folds),
        )

    @property
    def models(self) -> dict[str, FittedBooster]:
        merged: dict[str, FittedBooster] = {}
        for member in self.members:
            merged.update(member.models)
        return merged

    @property
    def treated_share(self) -> float | None:
        return self.members[2].treated_share  # the X member carries the constant propensity

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        rounds: dict[str, int] = {}
        for member in self.members:
            rounds.update(member.fit(train, val, outcome, settings))
        return rounds

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        arms = [member.predict_arms(features) for member in self.members]
        treated = np.mean([arm[0] for arm in arms], axis=0)
        control = np.mean([arm[1] for arm in arms], axis=0)
        return treated, control

    def score(self, features: np.ndarray) -> np.ndarray:
        return np.mean([member.score(features) for member in self.members], axis=0)


class CalibratedLearner:
    """An S or T learner whose two arm probabilities pass an isotonic map each.

    The map of the treated arm is fitted on the validation rows of the treated arm (predicted p1 against the outcome), the
    map of the control arm on the control rows. The validation rows also stop the boosters, a small overlap that the
    benchmark report states.
    """

    def __init__(self, base: SLearner | TLearner) -> None:
        self.base = base
        self.family: str = base.family
        self.tables: dict[str, IsotonicTable] = {}

    @property
    def models(self) -> dict[str, FittedBooster]:
        return self.base.models

    def fit(self, train: SplitArrays, val: SplitArrays, outcome: str, settings: BoosterSettings) -> dict[str, int]:
        rounds = self.base.fit(train, val, outcome, settings)
        treated, control = self.base.predict_arms(val.features)
        observed = val.outcome(outcome)
        treated_rows = val.treatment == 1
        control_rows = val.treatment == 0
        self.tables = {
            "treated": fit_isotonic(treated[treated_rows], observed[treated_rows]),
            "control": fit_isotonic(control[control_rows], observed[control_rows]),
        }
        return rounds

    def predict_arms(self, features: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        treated, control = self.base.predict_arms(features)
        return self.tables["treated"].apply(treated), self.tables["control"].apply(control)

    def score(self, features: np.ndarray) -> np.ndarray:
        treated, control = self.predict_arms(features)
        return treated - control


UpliftLearner = SLearner | TLearner | XLearner | DRLearner | EnsembleLearner | CalibratedLearner

LEARNERS: Final = {
    FAMILY_RESPONSE: ResponseLearner,
    FAMILY_S: SLearner,
    FAMILY_T: TLearner,
    FAMILY_X: XLearner,
    FAMILY_DR: DRLearner,
    FAMILY_ENSEMBLE: EnsembleLearner,
}
# Served uplift learner names (manifest ``learner``) to the family that implements them.
UPLIFT_LEARNER_FAMILIES: Final = {
    UPLIFT_LEARNER_S: FAMILY_S,
    UPLIFT_LEARNER_T: FAMILY_T,
    UPLIFT_LEARNER_X: FAMILY_X,
    UPLIFT_LEARNER_DR: FAMILY_DR,
    UPLIFT_LEARNER_ENSEMBLE: FAMILY_ENSEMBLE,
}
# The calibrated served names and the S or T family each one wraps.
CALIBRATED_LEARNER_FAMILIES: Final = {UPLIFT_LEARNER_S_ISOTONIC: FAMILY_S, UPLIFT_LEARNER_T_ISOTONIC: FAMILY_T}


def served_name(learner: str, calibration: str) -> str:
    """The served learner name of a family with a calibration: ``s_learner`` or ``s_learner_isotonic``."""
    return learner if calibration == CALIBRATION_NONE else f"{learner}_{calibration}"


def make_uplift_learner(name: str, overrides: Overrides | None = None, internal_folds: int | None = None) -> UpliftLearner:
    """A fresh, unfitted learner for a served uplift learner name. ``internal_folds`` is needed by DR and the ensemble."""
    if name in CALIBRATED_LEARNER_FAMILIES:
        base = TLearner(overrides) if CALIBRATED_LEARNER_FAMILIES[name] == FAMILY_T else SLearner(overrides)
        return CalibratedLearner(base)
    if name not in UPLIFT_LEARNER_FAMILIES:
        raise ValueError(f"unknown uplift learner {name!r}; expected one of {list(UPLIFT_LEARNERS)}")
    family = UPLIFT_LEARNER_FAMILIES[name]
    if family == FAMILY_DR:
        return DRLearner(overrides, internal_folds)
    if family == FAMILY_ENSEMBLE:
        return EnsembleLearner(overrides, internal_folds)
    if family == FAMILY_X:
        return XLearner(overrides)
    if family == FAMILY_T:
        return TLearner(overrides)
    return SLearner(overrides)


@dataclass(frozen=True)
class LearnerSpec:
    """One learner of a comparison: a served learner name, optional isotonic calibration, and tuned or shared settings.

    ``id`` is what reports and comparisons name (for example ``t_learner_isotonic``). ``tuned`` selects the frozen tuned
    overrides; ``overrides`` is filled from the tuned parameters file when the config is bound (see ``bind_tuned``).
    """

    id: str
    learner: str
    calibration: str = CALIBRATION_NONE
    tuned: bool = False
    internal_folds: int | None = None
    overrides: Mapping[str, Mapping[str, Any]] = field(default_factory=dict)

    def __post_init__(self) -> None:
        if not self.id or self.learner not in UPLIFT_LEARNER_FAMILIES:
            raise ValueError(f"learner spec {self.id!r} needs an id and a learner among {list(UPLIFT_LEARNER_FAMILIES)}")
        if self.calibration not in CALIBRATIONS:
            raise ValueError(f"learner spec {self.id!r}: calibration must be one of {list(CALIBRATIONS)}")
        if self.calibration == CALIBRATION_ISOTONIC and self.learner not in CALIBRATABLE_LEARNERS:
            raise ValueError(f"learner spec {self.id!r}: isotonic calibration applies to {list(CALIBRATABLE_LEARNERS)} only")
        served = served_name(self.learner, self.calibration)
        if self.id != served:
            # The id is the served name: the manifest ``learner`` and every report name the same model.
            raise ValueError(f"learner spec id must be its served name {served!r}, not {self.id!r}")

    @property
    def calibrated(self) -> bool:
        return self.calibration != CALIBRATION_NONE


def spec_from_name(name: str) -> LearnerSpec:
    """A plain served-name entry: the served learner with shared settings and no calibration."""
    return LearnerSpec(id=name, learner=name)


def learner_spec(raw: Any) -> LearnerSpec:
    """A learner entry of a config: a served name, or a mapping with id, learner, calibration, tuned, internal_folds."""
    if isinstance(raw, str):
        return spec_from_name(raw)
    if not isinstance(raw, Mapping):
        raise ValueError(f"a learner entry must be a name or a mapping, not {raw!r}")
    folds = raw.get("internal_folds")
    return LearnerSpec(
        id=str(raw["id"]),
        learner=str(raw["learner"]),
        calibration=str(raw.get("calibration", CALIBRATION_NONE)),
        tuned=bool(raw.get("tuned", False)),
        internal_folds=None if folds is None else int(folds),
    )


def bind_tuned(spec: LearnerSpec, tuned: Mapping[str, Mapping[str, Any]] | None) -> LearnerSpec:
    """The spec with the tuned overrides of its components. A spec that is not tuned keeps the shared settings."""
    if not spec.tuned:
        return spec
    if tuned is None:
        raise ValueError(f"learner {spec.id} uses tuned parameters, but the tuned parameters file does not exist yet")
    return replace(spec, overrides=dict(tuned))


def build_learner(spec: LearnerSpec) -> UpliftLearner:
    """A fresh, unfitted learner for a spec, calibrated when the spec says so."""
    base = make_uplift_learner(spec.learner, spec.overrides, spec.internal_folds)
    if spec.calibrated:
        if not isinstance(base, (SLearner, TLearner)):
            raise ValueError(f"learner spec {spec.id!r}: only S and T can be calibrated")
        return CalibratedLearner(base)
    return base


def causalml_reference(
    family: str,
    train: SplitArrays,
    outcome: str,
    eval_features: np.ndarray,
    params: dict[str, Any],
    rounds: int,
) -> np.ndarray:
    """The same learner built in causalml with ``rounds`` trees and no early stopping. Returns the uplift scores.

    Only used for cross-checks. ``params`` are the native XGBoost parameters; they are mapped to the sklearn API here.
    """
    from causalml.inference.meta import BaseSClassifier, XGBTClassifier  # noqa: PLC0415
    from xgboost import XGBClassifier  # noqa: PLC0415

    sklearn_params = {
        "n_estimators": rounds,
        "learning_rate": params["eta"],
        "max_depth": params["max_depth"],
        "tree_method": params["tree_method"],
        "device": params["device"],
        "max_bin": params["max_bin"],
        "random_state": params["seed"],
        "eval_metric": params["eval_metric"],
    }
    outcome_values = train.outcome(outcome)
    if family == FAMILY_T:
        model = XGBTClassifier(xgb_kwargs=sklearn_params)
        model.fit(train.features, treatment=train.treatment, y=outcome_values)
        return np.ravel(model.predict(eval_features, verbose=False))
    if family == FAMILY_S:
        model = BaseSClassifier(learner=XGBClassifier(**sklearn_params))
        model.fit(train.features, treatment=train.treatment, y=outcome_values)
        return np.ravel(model.predict(eval_features, verbose=False))
    raise ValueError("causalml reference exists for the S and T families only")
