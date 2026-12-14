"""Observed-outcome metrics of RQ1, their paired bootstrap draws and the statistics of the comparisons between learners.

Criteo has no true effect, so every metric here uses observed outcomes only (the uplift and policy metrics of the randomized
experiment): Qini coefficient, AUUC, uplift at k, IPW and DR policy value at top shares, and decile calibration.

Bootstrap: Poisson(1) row weights. Replicate r of every learner of one evaluation set uses the same weight vector, drawn from one
seeded stream, so differences between learners are paired. Each learner is evaluated in its own worker process: the worker
regenerates that stream from the seed, so the parallel draws equal the serial draws exactly.

Repeats: each CV repeat has its own out-of-fold predictions; the standard error of a CV difference includes the variation
between repeats (training variation), not only the row resampling inside a repeat.

Calibration: the response model scores response probability, not uplift, so its decile calibration against observed uplift is
not defined. Its ``calibration_mae`` is NaN and it has no decile table.
"""

from __future__ import annotations

import multiprocessing
from collections.abc import Mapping
from concurrent.futures import ProcessPoolExecutor
from dataclasses import dataclass
from typing import Any, Final

import numpy as np

from parley_ml.evaluation import observed_effect as observed
from parley_ml.evaluation.intervals import interval
from parley_ml.evaluation.known_effect import top_mask
from parley_ml.evaluation.multiplicity import normal_two_sided_p
from parley_ml.evaluation.uplift import RankedSample, curve_metrics, rank_sample
from parley_ml.uplift.benchmark import WORKER_START_METHOD
from parley_ml.uplift.rq1_config import RESPONSE_LEARNER, Rq1Protocol

NORMAL_97_5: Final = 1.959963984540054  # two-sided 95 % normal quantile
LOWER_IS_BETTER: Final[frozenset[str]] = frozenset({"calibration_mae"})
CALIBRATION_KEY: Final = "calibration_mae"
QINI_KEY: Final = "qini_coefficient"
AUUC_KEY: Final = "auuc"
PredictionSet = tuple[np.ndarray, np.ndarray, np.ndarray]  # (score, predicted arm 1, predicted arm 0)


def percent_label(share: float) -> str:
    return str(round(share * 100))


def uplift_key(protocol: Rq1Protocol) -> str:
    return f"uplift_top_{percent_label(protocol.uplift_share)}"


def metric_keys(protocol: Rq1Protocol) -> tuple[str, ...]:
    """Every metric of the protocol, in report order."""
    keys = [QINI_KEY, AUUC_KEY, uplift_key(protocol)]
    for share in protocol.policy_shares:
        keys.append(f"ipw_policy_top_{percent_label(share)}")
        keys.append(f"dr_policy_top_{percent_label(share)}")
    keys.append(CALIBRATION_KEY)
    return tuple(keys)


class ScoredSet:
    """One learner's scores on one evaluation set, with the sorting done once for all bootstrap draws."""

    def __init__(
        self,
        protocol: Rq1Protocol,
        score: np.ndarray,
        treatment: np.ndarray,
        outcome: np.ndarray,
        p_treated: np.ndarray,
        p_control: np.ndarray,
        propensity: float,
        calibrated: bool = True,
    ) -> None:
        self.protocol = protocol
        self.score = np.asarray(score, dtype=np.float64)
        self.treatment = np.asarray(treatment, dtype=np.float64)
        self.outcome = np.asarray(outcome, dtype=np.float64)
        self.p_treated = np.asarray(p_treated, dtype=np.float64)
        self.p_control = np.asarray(p_control, dtype=np.float64)
        self.propensity = propensity
        self.calibrated = calibrated
        self.sample: RankedSample = rank_sample(self.score, self.treatment, self.outcome)
        size = self.score.shape[0]
        self.masks: dict[float, np.ndarray] = {
            share: top_mask(self.sample.order, max(1, round(share * size))) for share in protocol.policy_shares
        }
        self.deciles = observed.decile_ids(self.sample.order, protocol.deciles) if calibrated else None

    def values(self, weights: np.ndarray | None = None) -> dict[str, float]:
        protocol = self.protocol
        curve = curve_metrics(self.sample, protocol.grid_points, protocol.uplift_share, weights)
        result: dict[str, float] = {
            QINI_KEY: curve["qini_coefficient"],
            AUUC_KEY: curve["auuc"],
            uplift_key(protocol): curve["uplift_at_k"],
        }
        for share, mask in self.masks.items():
            label = percent_label(share)
            result[f"ipw_policy_top_{label}"] = observed.ipw_policy_value(
                mask, self.treatment, self.outcome, weights, self.propensity
            )
            result[f"dr_policy_top_{label}"] = observed.dr_policy_value(
                mask, self.treatment, self.outcome, self.p_treated, self.p_control, weights, self.propensity
            )
        if self.calibrated:
            table = self.decile_table(weights)
            gap = table["predicted"] - table["observed"]
            result[CALIBRATION_KEY] = float(np.nanmean(np.abs(gap)))
        else:
            result[CALIBRATION_KEY] = float("nan")
        return result

    def decile_table(self, weights: np.ndarray | None = None) -> dict[str, np.ndarray]:
        if not self.calibrated or self.deciles is None:
            raise ValueError("this learner has no decile calibration (the response model scores response, not uplift)")
        return observed.decile_table(
            self.deciles, self.protocol.deciles, self.score, self.treatment, self.outcome, None, weights
        )


@dataclass(frozen=True)
class LearnerTask:
    """Raw prediction arrays of one learner and the shared outcome arrays, picklable for a worker process."""

    protocol: Rq1Protocol
    learner: str
    score: np.ndarray
    p_treated: np.ndarray
    p_control: np.ndarray
    treatment: np.ndarray
    outcome: np.ndarray
    propensity: float
    replicates: int
    seed: int


@dataclass(frozen=True)
class LearnerResult:
    learner: str
    point: dict[str, float]  # metrics on the unweighted set
    deciles: dict[str, list[float]] | None  # None for the response model
    draws: dict[str, np.ndarray]  # metric -> one value per replicate


def evaluate_learner(task: LearnerTask) -> LearnerResult:
    """Point metrics and the Poisson bootstrap of one learner. Runs in a worker process when several learners are evaluated."""
    calibrated = task.learner != RESPONSE_LEARNER
    scored = ScoredSet(
        task.protocol,
        task.score,
        task.treatment,
        task.outcome,
        task.p_treated,
        task.p_control,
        task.propensity,
        calibrated=calibrated,
    )
    point = scored.values()
    deciles = None
    if calibrated:
        deciles = {key: value.tolist() for key, value in scored.decile_table().items()}
    rng = np.random.default_rng(task.seed)
    size = task.score.shape[0]
    draws = {key: np.empty(task.replicates) for key in metric_keys(task.protocol)}
    for replicate in range(task.replicates):
        weights = rng.poisson(1.0, size).astype(np.float64)
        for key, value in scored.values(weights).items():
            draws[key][replicate] = value
    return LearnerResult(learner=task.learner, point=point, deciles=deciles, draws=draws)


def evaluate_learners(
    protocol: Rq1Protocol,
    triples: Mapping[str, PredictionSet],
    treatment: np.ndarray,
    outcome: np.ndarray,
    propensity: float,
    replicates: int,
    seed: int,
    workers: int,
) -> dict[str, LearnerResult]:
    """Evaluate every learner, one task each, on ``workers`` spawned processes (serial when ``workers`` is 1).

    Every task draws the same Poisson weight stream from ``seed``, so the results do not depend on the worker count.
    """
    tasks = [
        LearnerTask(
            protocol=protocol,
            learner=name,
            score=score,
            p_treated=treated,
            p_control=control,
            treatment=treatment,
            outcome=outcome,
            propensity=propensity,
            replicates=replicates,
            seed=seed,
        )
        for name, (score, treated, control) in triples.items()
    ]
    if workers <= 1 or len(tasks) == 1:
        results = [evaluate_learner(task) for task in tasks]
    else:
        context = multiprocessing.get_context(WORKER_START_METHOD)
        with ProcessPoolExecutor(max_workers=min(workers, len(tasks)), mp_context=context) as pool:
            results = list(pool.map(evaluate_learner, tasks))
    return {result.learner: result for result in results}


def repeat_difference(point_candidate: np.ndarray, point_baseline: np.ndarray, draws_candidate: np.ndarray, draws_baseline: np.ndarray) -> dict[str, Any]:
    """Paired difference over CV repeats.

    ``point_*`` hold one value per repeat, ``draws_*`` one row of bootstrap replicates per repeat. The standard error is the
    square root of (mean within-repeat bootstrap variance + variance of the repeat differences / repeats): the second term
    is the training variation between repeats, the first the resampling of rows.
    """
    diff_points = np.asarray(point_candidate, dtype=np.float64) - np.asarray(point_baseline, dtype=np.float64)
    diff_draws = np.asarray(draws_candidate, dtype=np.float64) - np.asarray(draws_baseline, dtype=np.float64)
    repeats = diff_points.shape[0]
    estimate = float(np.mean(diff_points))
    sampling_variance = float(np.mean(np.var(diff_draws, axis=1, ddof=1))) if diff_draws.shape[1] > 1 else 0.0
    training_variance = float(np.var(diff_points, ddof=1) / repeats) if repeats > 1 else 0.0
    standard_error = float(np.sqrt(sampling_variance + training_variance))
    return {
        "estimate": estimate,
        "standard_error": standard_error,
        "sampling_standard_error": float(np.sqrt(sampling_variance)),
        "training_standard_error": float(np.sqrt(training_variance)),
        "ci_low": estimate - NORMAL_97_5 * standard_error,
        "ci_high": estimate + NORMAL_97_5 * standard_error,
        "p_value": normal_two_sided_p(estimate, standard_error),
        "repeats": repeats,
    }


def split_difference(point_candidate: float, point_baseline: float, draws_candidate: np.ndarray, draws_baseline: np.ndarray) -> dict[str, Any]:
    """Paired difference on one split (the test split): percentile interval of the replicates, normal p-value."""
    diff_draws = np.asarray(draws_candidate, dtype=np.float64) - np.asarray(draws_baseline, dtype=np.float64)
    estimate = float(point_candidate - point_baseline)
    standard_error = float(np.std(diff_draws, ddof=1)) if diff_draws.shape[0] > 1 else 0.0
    low, high = interval(diff_draws)
    return {
        "estimate": estimate,
        "standard_error": standard_error,
        "ci_low": low,
        "ci_high": high,
        "p_value": normal_two_sided_p(estimate, standard_error),
        "replicates": int(diff_draws.shape[0]),
    }
