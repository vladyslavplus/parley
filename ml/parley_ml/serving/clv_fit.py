"""Pure NumPy/SciPy CLV fitter for per-organization refits.

Fits BG/NBD and Gamma-Gamma by maximum a posteriori in log-parameter space with a weak log-normal prior and
multi-start L-BFGS-B checks, then builds parameter-uncertainty draws from a deterministic customer bootstrap
(warm-started from the full-sample optimum). This module uses only the ``serve`` dependency group: no PyMC,
pandas, scikit-learn or matplotlib.
"""

from __future__ import annotations

import hashlib
from dataclasses import dataclass
from typing import Any, Final

import numpy as np
from scipy.optimize import minimize
from scipy.special import digamma, gammaln
from scipy.stats import rankdata

from parley_ml.serving.clv import (
    MAX_TENURE_DAYS,
    BetaGeoParameters,
    GammaGammaParameters,
    PosteriorDraws,
    population_prior_clv,
    validate_items,
)
from parley_ml.serving.settings import ClvFitConfig

MIN_PARAMETER: Final = 1e-4
MAX_RATE_PARAMETER: Final = 1e6
MAX_SHAPE_PARAMETER: Final = 1e4
A_EPSILON: Final = 0.002
A_SUM_MARGIN: Final = 1.001
EXTRA_MINIMUM: Final = 1e-4
MIN_GG_BOOTSTRAP_CUSTOMERS: Final = 2


class InsufficientDataError(ValueError):
    """The organization's feature summary cannot support a CLV fit."""


class FitConvergenceError(RuntimeError):
    """The optimizer or the bootstrap replays did not converge reliably."""


@dataclass(frozen=True)
class OrgClvFitResult:
    bg_nbd: BetaGeoParameters
    gamma_gamma: GammaGammaParameters
    posterior_draws: PosteriorDraws
    diagnostics: dict[str, Any]


def fit_bg_nbd(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    *,
    prior_sigma: float,
    restart_scales: tuple[float, ...] | list[float],
    max_relative_gradient: float,
    line_search_max_relative_gradient: float,
    max_relative_objective_gap: float,
) -> dict[str, Any]:
    """Fit BG/NBD by MAP in log-parameter space and verify the optimum with multi-start restarts."""
    x, t_x, big_t = _validated_rfm_arrays(frequency, recency, tenure)
    _validate_optimizer_inputs(
        prior_sigma,
        restart_scales,
        max_relative_gradient,
        line_search_max_relative_gradient,
        max_relative_objective_gap,
    )

    candidates: dict[str, dict[str, Any]] = {}
    for branch in ("low", "high"):
        start = _bg_start(x, big_t, branch)
        candidates[branch] = _optimize_bg(
            x,
            t_x,
            big_t,
            start,
            branch,
            prior_sigma=prior_sigma,
            compute_jacobian=True,
            line_search_max_relative_gradient=line_search_max_relative_gradient,
        )
    usable = {branch: entry for branch, entry in candidates.items() if entry["success"] and entry["finite"]}
    if not usable:
        branch = min(candidates, key=lambda name: candidates[name]["objective"] if candidates[name]["finite"] else np.inf)
        entry = candidates[branch]
        return _bg_result(entry, branch, [], max_relative_objective_gap, converged=False)
    branch = max(usable, key=lambda name: usable[name]["log_posterior"])
    primary = usable[branch]

    restarts: list[dict[str, Any]] = []
    best = primary
    best_entry_scale: float | None = None
    for scale in restart_scales:
        scaled = _scale_bg_parameters(best["parameters"], float(scale), branch)
        start = _bg_vector_from_parameters(scaled, branch)
        entry = _optimize_bg(
            x,
            t_x,
            big_t,
            start,
            branch,
            prior_sigma=prior_sigma,
            compute_jacobian=True,
            line_search_max_relative_gradient=line_search_max_relative_gradient,
        )
        entry["start_scale"] = float(scale)
        restarts.append(entry)
        if entry["success"] and entry["finite"] and entry["log_posterior"] > best["log_posterior"]:
            best = entry
            best_entry_scale = float(scale)
    all_entries = [primary, *restarts]
    best_log_posterior = best["log_posterior"]
    restart_rows = []
    for entry in restarts:
        gap = abs(entry["log_posterior"] - best_log_posterior) / max(abs(best_log_posterior), 1.0)
        restart_rows.append(
            {
                "start_scale": float(entry["start_scale"]),
                "success": bool(entry["success"]),
                "log_posterior": float(entry["log_posterior"]),
                "relative_objective_gap": float(gap),
            }
        )
    max_gap = max([0.0, *(row["relative_objective_gap"] for row in restart_rows)])
    primary_gap = abs(primary["log_posterior"] - best_log_posterior) / max(abs(best_log_posterior), 1.0)
    max_gap = max(max_gap, primary_gap if best_entry_scale is not None else 0.0)
    converged = bool(
        best["success"]
        and best["finite"]
        and best["relative_gradient"] <= max_relative_gradient
        and all(row["success"] for row in restart_rows)
        and max_gap <= max_relative_objective_gap
    )
    return _bg_result(best, branch, restart_rows, max_gap, converged=converged, max_relative_gradient=max_relative_gradient)


def fit_gamma_gamma(
    frequency: np.ndarray,
    monetary_value: np.ndarray,
    *,
    prior_sigma: float,
    restart_scales: tuple[float, ...] | list[float],
    max_relative_gradient: float,
    line_search_max_relative_gradient: float,
    max_relative_objective_gap: float,
) -> dict[str, Any]:
    """Fit Gamma-Gamma by MAP in unconstrained log space and verify the optimum with restarts.

    The fit is computed on mean-normalized monetary values (``m / mean(m)``) so the optimizer and the weak
    log-normal prior on ``v`` are scale-free. The returned ``v`` is multiplied back by the mean, so parameters are
    in the original monetary units; the prior on ``v`` applies to the mean-normalized scale. ``p`` and ``q`` are
    scale-invariant.
    """
    x, m = _validated_gg_arrays(frequency, monetary_value)
    _validate_optimizer_inputs(
        prior_sigma,
        restart_scales,
        max_relative_gradient,
        line_search_max_relative_gradient,
        max_relative_objective_gap,
    )
    if x.size == 0:
        raise InsufficientDataError("no repeat customers with positive monetary value for Gamma-Gamma")
    monetary_scale = float(np.mean(m))
    if not np.isfinite(monetary_scale) or monetary_scale <= 0.0:
        raise ValueError("Gamma-Gamma monetary scale must be positive and finite")
    start = _gg_start(x, m, monetary_scale)
    primary = _optimize_gg(
        x,
        m,
        start,
        prior_sigma=prior_sigma,
        monetary_scale=monetary_scale,
        line_search_max_relative_gradient=line_search_max_relative_gradient,
    )
    best = primary
    restarts_raw: list[dict[str, Any]] = []
    if primary["success"] and primary["finite"]:
        for restart_factor in restart_scales:
            scaled = _scale_gg_parameters(best["parameters"], float(restart_factor), monetary_scale)
            start = _gg_vector_from_parameters(scaled, monetary_scale)
            entry = _optimize_gg(
                x,
                m,
                start,
                prior_sigma=prior_sigma,
                monetary_scale=monetary_scale,
                line_search_max_relative_gradient=line_search_max_relative_gradient,
            )
            entry["start_scale"] = float(restart_factor)
            restarts_raw.append(entry)
            if entry["success"] and entry["finite"] and entry["log_posterior"] > best["log_posterior"]:
                best = entry
    best_log_posterior = best["log_posterior"]
    restart_rows = []
    for entry in restarts_raw:
        gap = abs(entry["log_posterior"] - best_log_posterior) / max(abs(best_log_posterior), 1.0)
        restart_rows.append(
            {
                "start_scale": float(entry["start_scale"]),
                "success": bool(entry["success"]),
                "log_posterior": float(entry["log_posterior"]),
                "relative_objective_gap": float(gap),
            }
        )
    max_gap = max([0.0, *(row["relative_objective_gap"] for row in restart_rows)])
    if best is not primary:
        max_gap = max(max_gap, abs(primary["log_posterior"] - best_log_posterior) / max(abs(best_log_posterior), 1.0))
    converged = bool(
        best["success"]
        and best["finite"]
        and best["relative_gradient"] <= max_relative_gradient
        and all(row["success"] for row in restart_rows)
        and max_gap <= max_relative_objective_gap
    )
    return {
        "parameters": best["parameters"],
        "optimizer": _optimizer_payload(best),
        "restarts": restart_rows,
        "max_relative_objective_gap": float(max_gap),
        "converged": converged,
    }


def fit_org_clv(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    monetary_value: np.ndarray,
    *,
    horizon_days: int,
    bootstrap_replicates: int,
    config: ClvFitConfig,
) -> OrgClvFitResult:
    """Fit one organization's BG/NBD and Gamma-Gamma and build deterministic bootstrap posterior draws."""
    x, t_x, big_t, m = _validated_org_arrays(frequency, recency, tenure, monetary_value)
    order = np.lexsort((m, big_t, t_x, x))
    x, t_x, big_t, m = x[order], t_x[order], big_t[order], m[order]
    if horizon_days < 1:
        raise ValueError("horizon_days must be positive")
    if bootstrap_replicates < 1:
        raise ValueError("bootstrap_replicates must be positive")
    if x.size < config.min_customers:
        raise InsufficientDataError("not enough customers for an organization CLV fit")
    gg_mask = (x >= 1) & (m > 0)
    gg_customers = int(gg_mask.sum())
    if gg_customers < config.min_repeat_customers:
        raise InsufficientDataError("not enough repeat customers with positive spend for Gamma-Gamma")

    bg_fit = fit_bg_nbd(
        x,
        t_x,
        big_t,
        prior_sigma=config.prior_sigma,
        restart_scales=config.restart_scales,
        max_relative_gradient=config.max_relative_gradient,
        line_search_max_relative_gradient=config.line_search_max_relative_gradient,
        max_relative_objective_gap=config.max_relative_objective_gap,
    )
    gg_fit = fit_gamma_gamma(
        x[gg_mask],
        m[gg_mask],
        prior_sigma=config.prior_sigma,
        restart_scales=config.restart_scales,
        max_relative_gradient=config.max_relative_gradient,
        line_search_max_relative_gradient=config.line_search_max_relative_gradient,
        max_relative_objective_gap=config.max_relative_objective_gap,
    )
    if not bg_fit["converged"] or not gg_fit["converged"]:
        raise FitConvergenceError("full-sample organization CLV fit did not converge")
    bg = BetaGeoParameters(**bg_fit["parameters"])
    gg = GammaGammaParameters(**gg_fit["parameters"])
    branch = str(bg_fit.get("branch", "low"))

    seed = _bootstrap_seed(x, t_x, big_t, m)
    rng = np.random.default_rng(seed)
    bg_draws: list[dict[str, float]] = []
    gg_draws: list[dict[str, float]] = []
    gg_scale = float(np.mean(m[gg_mask]))
    for _ in range(bootstrap_replicates):
        indices = rng.integers(0, x.size, size=x.size)
        sample_x = x[indices]
        sample_tx = t_x[indices]
        sample_t = big_t[indices]
        sample_m = m[indices]
        sample_gg = (sample_x >= 1) & (sample_m > 0)
        if int(sample_gg.sum()) < MIN_GG_BOOTSTRAP_CUSTOMERS:
            continue
        bg_entry = _optimize_bg(
            sample_x,
            sample_tx,
            sample_t,
            _bg_vector_from_parameters(bg_fit["parameters"], branch),
            branch,
            prior_sigma=config.prior_sigma,
            compute_jacobian=False,
            line_search_max_relative_gradient=config.line_search_max_relative_gradient,
        )
        if not (bg_entry["success"] and bg_entry["finite"]):
            continue
        if bg_entry["relative_gradient"] > config.max_relative_gradient:
            continue
        gg_entry = _optimize_gg(
            sample_x[sample_gg],
            sample_m[sample_gg],
            _gg_vector_from_parameters(gg_fit["parameters"], gg_scale),
            prior_sigma=config.prior_sigma,
            monetary_scale=gg_scale,
            line_search_max_relative_gradient=config.line_search_max_relative_gradient,
        )
        if not (gg_entry["success"] and gg_entry["finite"]):
            continue
        if gg_entry["relative_gradient"] > config.max_relative_gradient:
            continue
        bg_draws.append(bg_entry["parameters"])
        gg_draws.append(gg_entry["parameters"])

    success_ratio = len(bg_draws) / bootstrap_replicates
    if success_ratio < config.min_bootstrap_success_ratio or not bg_draws:
        raise FitConvergenceError("too few bootstrap replicates converged")
    draws = PosteriorDraws(
        method="bootstrap",
        bg_alpha=np.asarray([entry["alpha"] for entry in bg_draws], dtype=float),
        bg_r=np.asarray([entry["r"] for entry in bg_draws], dtype=float),
        bg_a=np.asarray([entry["a"] for entry in bg_draws], dtype=float),
        bg_b=np.asarray([entry["b"] for entry in bg_draws], dtype=float),
        gg_p=np.asarray([entry["p"] for entry in gg_draws], dtype=float),
        gg_q=np.asarray([entry["q"] for entry in gg_draws], dtype=float),
        gg_v=np.asarray([entry["v"] for entry in gg_draws], dtype=float),
    )
    prior = population_prior_clv(bg, gg, float(horizon_days))
    diagnostics = {
        "customers": int(x.size),
        "repeat_customers": int((x >= 1).sum()),
        "gg_customers": gg_customers,
        "frequency_monetary_pearson": _correlation(x[gg_mask], m[gg_mask], method="pearson"),
        "frequency_monetary_spearman": _correlation(x[gg_mask], m[gg_mask], method="spearman"),
        "population_mean_spend": float(gg.v * gg.p / (gg.q - 1.0)),
        "purchase_rate_per_day": float(bg.r / bg.alpha),
        "population_prior_clv": float(prior.clv),
        "bootstrap_replicates_succeeded": len(bg_draws),
    }
    return OrgClvFitResult(bg_nbd=bg, gamma_gamma=gg, posterior_draws=draws, diagnostics=diagnostics)


def _validate_optimizer_inputs(
    prior_sigma: float,
    restart_scales: tuple[float, ...] | list[float],
    max_relative_gradient: float,
    line_search_max_relative_gradient: float,
    max_relative_objective_gap: float,
) -> None:
    if prior_sigma <= 0:
        raise ValueError("prior_sigma must be positive")
    if max_relative_gradient <= 0 or max_relative_objective_gap <= 0:
        raise ValueError("optimizer tolerances must be positive")
    if not 0.0 < line_search_max_relative_gradient <= max_relative_gradient:
        raise ValueError("line_search_max_relative_gradient must be in (0, max_relative_gradient]")
    if any(scale <= 0 or scale == 1.0 for scale in restart_scales):
        raise ValueError("restart_scales must be positive factors other than 1")


def _validated_rfm_arrays(
    frequency: np.ndarray, recency: np.ndarray, tenure: np.ndarray
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    x = np.asarray(frequency, dtype=float).reshape(-1)
    t_x = np.asarray(recency, dtype=float).reshape(-1)
    big_t = np.asarray(tenure, dtype=float).reshape(-1)
    if not (x.shape == t_x.shape == big_t.shape):
        raise ValueError("frequency, recency and tenure must have the same length")
    if x.size == 0:
        raise InsufficientDataError("at least one customer is required")
    for values in (x, t_x, big_t):
        if not np.all(np.isfinite(values)):
            raise ValueError("customer features must be finite")
    if np.any(x < 0) or np.any(big_t < 0) or np.any(big_t > MAX_TENURE_DAYS):
        raise ValueError("frequency and tenure are outside the model domain")
    validity = validate_items(x, t_x, big_t)
    if not bool(validity.valid.all()):
        raise ValueError("customer features are outside the model domain")
    return x, t_x, big_t


def _validated_gg_arrays(frequency: np.ndarray, monetary_value: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    x = np.asarray(frequency, dtype=float).reshape(-1)
    m = np.asarray(monetary_value, dtype=float).reshape(-1)
    if x.shape != m.shape:
        raise ValueError("frequency and monetary_value must have the same length")
    if not (np.all(np.isfinite(x)) and np.all(np.isfinite(m))):
        raise ValueError("Gamma-Gamma inputs must be finite")
    if np.any(x < 1) or np.any(np.mod(x, 1.0) != 0.0) or np.any(m <= 0):
        raise ValueError("Gamma-Gamma inputs need a positive integer frequency and positive monetary_value")
    return x, m


def _validated_org_arrays(
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    monetary_value: np.ndarray,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    x, t_x, big_t = _validated_rfm_arrays(frequency, recency, tenure)
    m = np.asarray(monetary_value, dtype=float).reshape(-1)
    if m.shape != x.shape:
        raise ValueError("customer feature arrays must have the same length")
    if not np.all(np.isfinite(m)) or np.any(m < 0):
        raise ValueError("monetary_value must be finite and non-negative")
    return x, t_x, big_t, m


def _bg_loglik_and_gradient(
    x: np.ndarray, t_x: np.ndarray, big_t: np.ndarray, r: float, alpha: float, a: float, b: float
) -> tuple[float, float, float, float, float]:
    log_alpha = np.log(alpha)
    log_alpha_tx = np.log(alpha + t_x)
    log_alpha_t = np.log(alpha + big_t)
    with np.errstate(all="ignore"):
        d1 = (
            gammaln(r + x)
            - gammaln(r)
            + gammaln(a + b)
            + gammaln(b + x)
            - gammaln(b)
            - gammaln(a + b + x)
        )
        d2 = r * log_alpha - (r + x) * log_alpha_tx
        log_ratio = log_alpha_tx - log_alpha_t
        log_c3 = (r + x) * log_ratio
        positive = x > 0
        safe_denominator = np.where(positive, b + x - 1.0, 1.0)
        log_c4 = np.where(positive, np.log(a) - np.log(safe_denominator), -np.inf)
        log_z = np.logaddexp(log_c3, log_c4)
        logp = d1 + d2 + log_z
        loglik = float(np.sum(logp))
        weight3 = np.exp(log_c3 - log_z)
        weight4 = np.where(positive, np.exp(log_c4 - log_z), 0.0)
        grad_r = float(
            np.sum(
                digamma(r + x)
                - digamma(r)
                + log_alpha
                - log_alpha_tx
                + weight3 * log_ratio
            )
        )
        grad_alpha = float(
            np.sum(
                r / alpha
                - (r + x) / (alpha + t_x)
                + weight3 * (r + x) * (1.0 / (alpha + t_x) - 1.0 / (alpha + big_t))
            )
        )
        grad_a = float(
            np.sum(
                digamma(a + b)
                - digamma(a + b + x)
                + weight4 / a
            )
        )
        grad_b = float(
            np.sum(
                digamma(a + b)
                + digamma(b + x)
                - digamma(b)
                - digamma(a + b + x)
                - weight4 / safe_denominator
            )
        )
    return loglik, grad_r, grad_alpha, grad_a, grad_b


def _bg_bounds(branch: str) -> list[tuple[float, float]]:
    log_min = float(np.log(MIN_PARAMETER))
    log_rate = float(np.log(MAX_RATE_PARAMETER))
    log_shape = float(np.log(MAX_SHAPE_PARAMETER))
    log_extra = float(np.log(1e5))
    if branch == "low":
        return [
            (log_min, log_shape),
            (log_min, log_rate),
            (log_min, float(np.log(1.0 - A_EPSILON))),
            (float(np.log(EXTRA_MINIMUM)), log_extra),
        ]
    return [
        (log_min, log_shape),
        (log_min, log_rate),
        (float(np.log(1.0 + A_EPSILON)), log_shape),
        (log_min, log_extra),
    ]


def _bg_objective_gradient(
    vector: np.ndarray,
    x: np.ndarray,
    t_x: np.ndarray,
    big_t: np.ndarray,
    prior_sigma: float,
    branch: str,
) -> tuple[float, np.ndarray, dict[str, float]]:
    u_r, u_alpha, u_a, u_b = (float(value) for value in vector)
    r = float(np.exp(u_r))
    alpha = float(np.exp(u_alpha))
    a = float(np.exp(u_a))
    extra = float(np.exp(u_b))
    with np.errstate(all="ignore"):
        if branch == "low":
            b = A_SUM_MARGIN - a + extra
        else:
            b = extra
        loglik, grad_r, grad_alpha, grad_a, grad_b = _bg_loglik_and_gradient(x, t_x, big_t, r, alpha, a, b)
        if not np.isfinite(loglik):
            return 1e300, np.zeros(4, dtype=float), {"alpha": alpha, "r": r, "a": a, "b": b, "log_posterior": -np.inf}
        log_b = float(np.log(b))
        inv_sigma_sq = 1.0 / (prior_sigma * prior_sigma)
        prior = 0.5 * (u_r * u_r + u_alpha * u_alpha + u_a * u_a + log_b * log_b) * inv_sigma_sq
        objective = -loglik + prior
        grad_lik_r = r * grad_r
        grad_lik_alpha = alpha * grad_alpha
        if branch == "low":
            grad_lik_a = a * (grad_a - grad_b)
            grad_lik_b = extra * grad_b
            prior_a = (u_a - (a / b) * log_b) * inv_sigma_sq
            prior_b = (extra / b) * log_b * inv_sigma_sq
        else:
            grad_lik_a = a * grad_a
            grad_lik_b = b * grad_b
            prior_a = u_a * inv_sigma_sq
            prior_b = log_b * inv_sigma_sq
        gradient = np.array(
            [
                -grad_lik_r + u_r * inv_sigma_sq,
                -grad_lik_alpha + u_alpha * inv_sigma_sq,
                -grad_lik_a + prior_a,
                -grad_lik_b + prior_b,
            ],
            dtype=float,
        )
    parameters = {
        "alpha": alpha,
        "r": r,
        "a": a,
        "b": b,
    }
    return float(objective), gradient, {**parameters, "log_posterior": float(loglik - prior)}


def _bg_start(x: np.ndarray, big_t: np.ndarray, branch: str) -> np.ndarray:
    total_frequency = float(np.sum(x))
    total_tenure = float(np.sum(big_t))
    rate = total_frequency / total_tenure if total_tenure > 0 and total_frequency > 0 else 0.01
    alpha0 = float(np.clip(1.0 / rate, MIN_PARAMETER, 1e4))
    r0 = 1.0
    if branch == "low":
        a0 = 0.5
        b0 = 1.2
        extra0 = max(b0 - (A_SUM_MARGIN - a0), EXTRA_MINIMUM * 10)
        return np.array([np.log(r0), np.log(alpha0), np.log(a0), np.log(extra0)], dtype=float)
    a0 = 1.5
    b0 = 1.5
    return np.array([np.log(r0), np.log(alpha0), np.log(a0), np.log(b0)], dtype=float)


def _bg_vector_from_parameters(parameters: dict[str, float], branch: str) -> np.ndarray:
    r = float(parameters["r"])
    alpha = float(parameters["alpha"])
    a = float(parameters["a"])
    b = float(parameters["b"])
    if branch == "low":
        extra = max(b - (A_SUM_MARGIN - a), EXTRA_MINIMUM)
        vector = np.array([np.log(r), np.log(alpha), np.log(a), np.log(extra)], dtype=float)
    else:
        vector = np.array([np.log(r), np.log(alpha), np.log(a), np.log(b)], dtype=float)
    bounds = _bg_bounds(branch)
    for index, (low, high) in enumerate(bounds):
        vector[index] = np.clip(vector[index], low + 1e-12, high - 1e-12)
    if branch == "low":
        a_fixed = float(np.exp(vector[2]))
        extra_fixed = float(np.exp(vector[3]))
        vector[2] = np.clip(vector[2], bounds[2][0] + 1e-12, bounds[2][1] - 1e-12)
        if A_SUM_MARGIN - a_fixed + extra_fixed <= A_SUM_MARGIN:
            vector[3] = max(vector[3], bounds[3][0] + 1e-6)
    return vector


def _scale_bg_parameters(parameters: dict[str, float], scale: float, branch: str) -> dict[str, float]:
    scaled = {
        "r": max(parameters["r"] * scale, MIN_PARAMETER),
        "alpha": min(max(parameters["alpha"] * scale, MIN_PARAMETER), MAX_RATE_PARAMETER - 1e-6),
        "a": max(parameters["a"] * scale, MIN_PARAMETER),
        "b": max(parameters["b"] * scale, MIN_PARAMETER),
    }
    if branch == "low":
        scaled["a"] = min(scaled["a"], 1.0 - A_EPSILON - 1e-6)
        minimum_b = A_SUM_MARGIN - scaled["a"] + EXTRA_MINIMUM * 2
        scaled["b"] = max(scaled["b"], minimum_b)
    else:
        scaled["a"] = max(scaled["a"], 1.0 + A_EPSILON + 1e-6)
    return scaled


def _optimize_bg(
    x: np.ndarray,
    t_x: np.ndarray,
    big_t: np.ndarray,
    start: np.ndarray,
    branch: str,
    *,
    prior_sigma: float,
    compute_jacobian: bool,
    line_search_max_relative_gradient: float,
) -> dict[str, Any]:
    bounds = _bg_bounds(branch)
    vector = np.asarray(start, dtype=float).copy()
    for index, (low, high) in enumerate(bounds):
        vector[index] = np.clip(vector[index], low + 1e-12, high - 1e-12)

    def objective(current: np.ndarray) -> tuple[float, np.ndarray]:
        value, gradient, _ = _bg_objective_gradient(current, x, t_x, big_t, prior_sigma, branch)
        return value, gradient

    result = minimize(
        objective,
        vector,
        jac=True,
        method="L-BFGS-B",
        bounds=bounds,
        options={"ftol": 1e-14, "gtol": 1e-6, "maxiter": 1000},
    )
    value, gradient, info = _bg_objective_gradient(result.x, x, t_x, big_t, prior_sigma, branch)
    log_posterior = float(-value)
    projected = _projected_gradient(result.x, gradient, bounds)
    gradient_norm = float(np.linalg.norm(projected))
    relative_gradient = gradient_norm / max(abs(log_posterior), 1.0)
    finite = bool(
        np.isfinite(value)
        and np.isfinite(gradient_norm)
        and np.all(np.isfinite(result.x))
        and all(np.isfinite(info.get(name, np.nan)) for name in ("alpha", "r", "a", "b"))
    )
    status = int(getattr(result, "status", 0))
    success = _solver_succeeded(
        result,
        finite=finite,
        relative_gradient=relative_gradient,
        line_search_max_relative_gradient=line_search_max_relative_gradient,
    )
    parameters = {name: float(info[name]) for name in ("alpha", "r", "a", "b")}
    return {
        "parameters": parameters,
        "parameters_with_derived": {
            **parameters,
            "phi_dropout": float(parameters["a"] / (parameters["a"] + parameters["b"])),
            "kappa_dropout": float(parameters["a"] + parameters["b"]),
        },
        "optimizer": {
            "success": success,
            "status": status,
            "message": str(result.message),
            "iterations": int(getattr(result, "nit", 0)),
            "objective": float(value),
            "log_posterior": log_posterior,
            "gradient_norm": gradient_norm,
            "relative_gradient": relative_gradient,
        },
        "success": success,
        "finite": finite,
        "objective": float(value),
        "log_posterior": log_posterior,
        "relative_gradient": relative_gradient,
        "branch": branch,
    }


def _solver_succeeded(
    result: Any,
    *,
    finite: bool,
    relative_gradient: float,
    line_search_max_relative_gradient: float,
) -> bool:
    """L-BFGS-B success, also accepting line-search noise (status 2) when the projected gradient is small."""
    if bool(result.success):
        return True
    return bool(
        int(getattr(result, "status", 0)) == 2
        and finite
        and relative_gradient <= line_search_max_relative_gradient
    )


def _projected_gradient(vector: np.ndarray, gradient: np.ndarray, bounds: list[tuple[float, float]]) -> np.ndarray:
    """Gradient with components blocked by an active bound removed (the KKT projected gradient)."""
    projected = np.asarray(gradient, dtype=float).copy()
    for index, (low, high) in enumerate(bounds):
        if vector[index] <= low + 1e-9 and projected[index] > 0.0:
            projected[index] = 0.0
        elif vector[index] >= high - 1e-9 and projected[index] < 0.0:
            projected[index] = 0.0
    return projected


def _bg_result(
    entry: dict[str, Any],
    branch: str,
    restarts: list[dict[str, Any]],
    max_gap: float,
    *,
    converged: bool,
    max_relative_gradient: float | None = None,
) -> dict[str, Any]:
    optimizer = dict(entry["optimizer"])
    if max_relative_gradient is not None:
        optimizer["within_gradient_tolerance"] = bool(entry["relative_gradient"] <= max_relative_gradient)
    return {
        "parameters": entry["parameters"],
        "derived": {
            "purchase_rate_per_day": float(entry["parameters"]["r"] / entry["parameters"]["alpha"]),
            "phi_dropout": float(
                entry["parameters"]["a"] / (entry["parameters"]["a"] + entry["parameters"]["b"])
            ),
        },
        "optimizer": optimizer,
        "restarts": restarts,
        "max_relative_objective_gap": float(max_gap),
        "converged": converged,
        "branch": branch,
    }


def _optimizer_payload(entry: dict[str, Any]) -> dict[str, Any]:
    return {
        "success": bool(entry["success"]),
        "message": str(entry["optimizer"]["message"]),
        "iterations": int(entry["optimizer"]["iterations"]),
        "objective": float(entry["objective"]),
        "log_posterior": float(entry["log_posterior"]),
        "gradient_norm": float(entry["optimizer"]["gradient_norm"]),
        "relative_gradient": float(entry["relative_gradient"]),
    }


def _gg_loglik_and_gradient(
    x: np.ndarray, m: np.ndarray, p: float, q: float, v: float
) -> tuple[float, float, float, float]:
    px = p * x
    log_m = np.log(m)
    log_x = np.log(x)
    w = x * m + v
    log_w = np.log(w)
    log_v = np.log(v)
    with np.errstate(all="ignore"):
        loglik_i = (
            gammaln(px + q)
            - gammaln(px)
            - gammaln(q)
            + q * log_v
            + (px - 1.0) * log_m
            + px * log_x
            - (px + q) * log_w
        )
        loglik = float(np.sum(loglik_i))
        grad_p = float(np.sum(x * (digamma(px + q) - digamma(px) + log_m + log_x - log_w)))
        grad_q = float(np.sum(digamma(px + q) - digamma(q) + log_v - log_w))
        grad_v = float(np.sum(-(px + q) / w + q / v))
    return loglik, grad_p, grad_q, grad_v


def _gg_bounds() -> list[tuple[float, float]]:
    log_min = float(np.log(MIN_PARAMETER))
    log_shape = float(np.log(MAX_SHAPE_PARAMETER))
    log_v = float(np.log(MAX_RATE_PARAMETER))
    return [(log_min, log_shape), (log_min, log_shape), (log_min, log_v)]


def _gg_objective_gradient(
    vector: np.ndarray,
    x: np.ndarray,
    m: np.ndarray,
    prior_sigma: float,
) -> tuple[float, np.ndarray, dict[str, float]]:
    u_p, u_qm1, u_v = (float(value) for value in vector)
    p = float(np.exp(u_p))
    q = float(1.0 + np.exp(u_qm1))
    v = float(np.exp(u_v))
    with np.errstate(all="ignore"):
        loglik, grad_p, grad_q, grad_v = _gg_loglik_and_gradient(x, m, p, q, v)
        if not np.isfinite(loglik):
            return 1e300, np.zeros(3, dtype=float), {"p": p, "q": q, "v": v}
        inv_sigma_sq = 1.0 / (prior_sigma * prior_sigma)
        prior = 0.5 * (u_p * u_p + u_qm1 * u_qm1 + u_v * u_v) * inv_sigma_sq
        objective = -loglik + prior
        gradient = np.array(
            [
                -p * grad_p + u_p * inv_sigma_sq,
                -(q - 1.0) * grad_q + u_qm1 * inv_sigma_sq,
                -v * grad_v + u_v * inv_sigma_sq,
            ],
            dtype=float,
        )
    return float(objective), gradient, {"p": p, "q": q, "v": v, "log_posterior": float(loglik - prior)}


def _gg_start(x: np.ndarray, m: np.ndarray, monetary_scale: float) -> np.ndarray:
    normalized_mean = float(np.mean(m)) / monetary_scale
    v0 = float(np.clip(normalized_mean, MIN_PARAMETER, MAX_RATE_PARAMETER / 10.0))
    return np.array([np.log(1.0), np.log(1.0), np.log(v0)], dtype=float)


def _gg_vector_from_parameters(parameters: dict[str, float], monetary_scale: float) -> np.ndarray:
    vector = np.array(
        [
            np.log(parameters["p"]),
            np.log(parameters["q"] - 1.0),
            np.log(parameters["v"] / monetary_scale),
        ],
        dtype=float,
    )
    bounds = _gg_bounds()
    for index, (low, high) in enumerate(bounds):
        vector[index] = np.clip(vector[index], low + 1e-12, high - 1e-12)
    return vector


def _scale_gg_parameters(
    parameters: dict[str, float], scale: float, monetary_scale: float
) -> dict[str, float]:
    normalized_v = parameters["v"] / monetary_scale
    return {
        "p": min(max(parameters["p"] * scale, MIN_PARAMETER), MAX_SHAPE_PARAMETER - 1e-6),
        "q": min(max((parameters["q"] - 1.0) * scale, MIN_PARAMETER), MAX_SHAPE_PARAMETER - 1e-6) + 1.0,
        "v": min(max(normalized_v * scale, MIN_PARAMETER), MAX_RATE_PARAMETER - 1e-6) * monetary_scale,
    }


def _optimize_gg(
    x: np.ndarray,
    m: np.ndarray,
    start: np.ndarray,
    *,
    prior_sigma: float,
    monetary_scale: float,
    line_search_max_relative_gradient: float,
) -> dict[str, Any]:
    bounds = _gg_bounds()
    normalized_m = np.asarray(m, dtype=float) / monetary_scale
    vector = np.asarray(start, dtype=float).copy()
    for index, (low, high) in enumerate(bounds):
        vector[index] = np.clip(vector[index], low + 1e-12, high - 1e-12)

    def objective(current: np.ndarray) -> tuple[float, np.ndarray]:
        value, gradient, _ = _gg_objective_gradient(current, x, normalized_m, prior_sigma)
        return value, gradient

    result = minimize(
        objective,
        vector,
        jac=True,
        method="L-BFGS-B",
        bounds=bounds,
        options={"ftol": 1e-14, "gtol": 1e-6, "maxiter": 1000},
    )
    value, gradient, info = _gg_objective_gradient(result.x, x, normalized_m, prior_sigma)
    log_posterior = float(-value)
    projected = _projected_gradient(result.x, gradient, bounds)
    gradient_norm = float(np.linalg.norm(projected))
    relative_gradient = gradient_norm / max(abs(log_posterior), 1.0)
    finite = bool(
        np.isfinite(value)
        and np.isfinite(gradient_norm)
        and np.all(np.isfinite(result.x))
        and all(np.isfinite(info.get(name, np.nan)) for name in ("p", "q", "v"))
        and info.get("q", 0.0) > 1.0
    )
    status = int(getattr(result, "status", 0))
    success = _solver_succeeded(
        result,
        finite=finite,
        relative_gradient=relative_gradient,
        line_search_max_relative_gradient=line_search_max_relative_gradient,
    )
    parameters = {
        "p": float(info["p"]),
        "q": float(info["q"]),
        "v": float(info["v"]) * monetary_scale,
    }
    return {
        "parameters": parameters,
        "optimizer": {
            "success": success,
            "status": status,
            "message": str(result.message),
            "iterations": int(getattr(result, "nit", 0)),
            "objective": float(value),
            "log_posterior": log_posterior,
            "gradient_norm": gradient_norm,
            "relative_gradient": relative_gradient,
        },
        "success": success,
        "finite": finite,
        "objective": float(value),
        "log_posterior": log_posterior,
        "relative_gradient": relative_gradient,
    }


def _bootstrap_seed(
    x: np.ndarray, t_x: np.ndarray, big_t: np.ndarray, m: np.ndarray
) -> int:
    order = np.lexsort((m, big_t, t_x, x))
    digest = hashlib.sha256()
    for values in (x, t_x, big_t, m):
        digest.update(np.ascontiguousarray(values[order], dtype=np.float64).tobytes())
    return int.from_bytes(digest.digest()[:16], "little")


def _correlation(x: np.ndarray, m: np.ndarray, *, method: str) -> float | None:
    if x.size < 2:
        return None
    if method == "spearman":
        a = rankdata(x, method="average")
        b = rankdata(m, method="average")
    else:
        a = x
        b = m
    if np.std(a) == 0.0 or np.std(b) == 0.0:
        return None
    value = float(np.corrcoef(a, b)[0, 1])
    return value if np.isfinite(value) else None
