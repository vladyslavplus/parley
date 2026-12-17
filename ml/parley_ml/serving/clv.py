"""Closed-form CLV functions for the scoring service: BG/NBD and Gamma-Gamma with saved MAP parameters.

Pure numpy and scipy, no PyMC, so the serving image stays small. Formulas follow Fader, Hardie and Lee (2005)
for BG/NBD and Fader and Hardie (2013) for Gamma-Gamma, in the form used by PyMC-Marketing 1.3.0. A test compares
the results with PyMC-Marketing on a fixed customer set (``tests/test_clv_closed_form.py``).

Inputs are the RFM summary columns: ``frequency`` (repeat purchase days, an integer), ``recency`` (days between first
and last purchase), ``tenure`` (days between first purchase and the end of observation), and the horizon in days.

Per-item validity. ``validate_items`` returns a boolean mask and a reason per item. The scoring service rejects
invalid items one by one (``rejected`` in the response) and scores the rest. The functions here return NaN for
rejected items and for items whose closed form is not finite. A bad batch never raises for one item. Only the
horizon is a request-level value, and an invalid horizon raises ``ValueError``.

Numerical domain. The Gauss hypergeometric function overflows where the repeat count is close to the tenure and the
horizon is 10 years (``MAX_HORIZON_DAYS``). The direct form is used first; when it is not finite, the Pfaff transform
``2F1(A, B; C; z) = (1 - z)^-A 2F1(A, C - B; C; z / (z - 1))`` is used. Items that are still not finite are returned
as NaN with reason ``numeric_domain``. Checked on a grid of frequencies up to 10,000 days, tenures up to 36,500 days,
and horizons from 1 to 3,650 days (against mpmath during development): the only non-finite results were at horizon
3,650 with frequency between 365 and 1,000 and tenure equal to frequency.

Gamma-Gamma. Customers with no repeat purchases, or with a mean repeat value at or below zero (net refunds), get the
population mean spend ``v * p / (q - 1)``. The Gamma-Gamma model is fitted only on customers with a positive mean repeat
value, so the individual term does not apply to the others.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from typing import Any, Final

import numpy as np
from scipy.special import expit, hyp2f1

MAX_TENURE_DAYS: Final = 36_500
MAX_HORIZON_DAYS: Final = 3_650

REASON_FREQUENCY_NOT_INTEGER: Final = "frequency_not_integer"
REASON_FREQUENCY_RANGE: Final = "frequency_out_of_range"
REASON_RECENCY_RANGE: Final = "recency_out_of_range"
REASON_TENURE_RANGE: Final = "tenure_out_of_range"


@dataclass(frozen=True)
class BetaGeoParameters:
    alpha: float
    r: float
    a: float
    b: float

    def __post_init__(self) -> None:
        if min(self.alpha, self.r, self.a, self.b) <= 0:
            raise ValueError("BG/NBD parameters must be positive")
        if self.a == 1.0:
            raise ValueError("BG/NBD parameter a must not equal 1")
        if self.a + self.b <= 1.0:
            raise ValueError("BG/NBD requires a + b > 1 so that a + b + x - 1 is positive for every frequency x")


@dataclass(frozen=True)
class GammaGammaParameters:
    p: float
    q: float
    v: float

    def __post_init__(self) -> None:
        if min(self.p, self.v) <= 0:
            raise ValueError("Gamma-Gamma parameters p and v must be positive")
        if self.q <= 1.0:
            raise ValueError("Gamma-Gamma requires q > 1 for a finite population mean")


@dataclass(frozen=True)
class ItemValidity:
    """Per-item validity: ``valid[i]`` is False when item i is rejected, and ``reasons[i]`` says why."""

    valid: np.ndarray
    reasons: tuple[str | None, ...]


@dataclass(frozen=True)
class PosteriorDraws:
    """Thinned posterior parameter draws for BG/NBD and Gamma-Gamma (one array per parameter)."""

    method: str
    bg_alpha: np.ndarray
    bg_r: np.ndarray
    bg_a: np.ndarray
    bg_b: np.ndarray
    gg_p: np.ndarray
    gg_q: np.ndarray
    gg_v: np.ndarray

    def __post_init__(self) -> None:
        if not isinstance(self.method, str) or not self.method:
            raise ValueError("posterior draws method must be a non-empty string")
        for name in ("bg_alpha", "bg_r", "bg_a", "bg_b", "gg_p", "gg_q", "gg_v"):
            values = np.asarray(getattr(self, name), dtype=float)
            if values.ndim != 1 or values.size == 0:
                raise ValueError(f"posterior draw {name} must be a non-empty one-dimensional array")
            if not np.all(np.isfinite(values)):
                raise ValueError(f"posterior draw {name} must be finite")
            object.__setattr__(self, name, values)
        lengths = {getattr(self, name).size for name in ("bg_alpha", "bg_r", "bg_a", "bg_b", "gg_p", "gg_q", "gg_v")}
        if len(lengths) != 1:
            raise ValueError("posterior draws must have the same count for every parameter")
        if np.any(self.bg_alpha <= 0) or np.any(self.bg_r <= 0) or np.any(self.bg_a <= 0) or np.any(self.bg_b <= 0):
            raise ValueError("posterior BG/NBD draws must be positive")
        if np.any(self.bg_a == 1.0):
            raise ValueError("posterior BG/NBD draws must not have a equal to 1")
        if np.any(self.bg_a + self.bg_b <= 1.0):
            raise ValueError("posterior BG/NBD draws require a + b > 1")
        if np.any(self.gg_p <= 0) or np.any(self.gg_v <= 0):
            raise ValueError("posterior Gamma-Gamma draws p and v must be positive")
        if np.any(self.gg_q <= 1.0):
            raise ValueError("posterior Gamma-Gamma draws require q > 1")

    @property
    def count(self) -> int:
        return int(self.bg_alpha.size)


@dataclass(frozen=True)
class PopulationPriorClv:
    expected_purchases: float
    expected_spend: float
    clv: float
    clv_low: float | None = None
    clv_high: float | None = None


def parse_posterior_draws(raw: Any) -> PosteriorDraws:
    """Parse the ``posterior_draws`` object of ``fit.json`` or ``parameters.json``."""
    if not isinstance(raw, Mapping):
        raise ValueError("posterior_draws must be a mapping")
    method = raw.get("method")
    if not isinstance(method, str) or not method:
        raise ValueError("posterior_draws.method must be a non-empty string")
    count = raw.get("count")
    if isinstance(count, bool) or not isinstance(count, int) or count < 1:
        raise ValueError("posterior_draws.count must be a positive integer")
    bg = raw.get("bg_nbd")
    gg = raw.get("gamma_gamma")
    if not isinstance(bg, Mapping) or not isinstance(gg, Mapping):
        raise ValueError("posterior_draws must hold bg_nbd and gamma_gamma mappings")
    try:
        bg_alpha = _draw_sequence(bg, "alpha")
        bg_r = _draw_sequence(bg, "r")
        bg_a = _draw_sequence(bg, "a")
        bg_b = _draw_sequence(bg, "b")
        gg_p = _draw_sequence(gg, "p")
        gg_q = _draw_sequence(gg, "q")
        gg_v = _draw_sequence(gg, "v")
    except (TypeError, ValueError) as error:
        raise ValueError("posterior draws hold invalid parameter arrays") from error
    lengths = {len(values) for values in (bg_alpha, bg_r, bg_a, bg_b, gg_p, gg_q, gg_v)}
    if lengths != {count}:
        raise ValueError("posterior_draws.count must equal every parameter draw count")
    return PosteriorDraws(
        method=method,
        bg_alpha=np.asarray(bg_alpha, dtype=float),
        bg_r=np.asarray(bg_r, dtype=float),
        bg_a=np.asarray(bg_a, dtype=float),
        bg_b=np.asarray(bg_b, dtype=float),
        gg_p=np.asarray(gg_p, dtype=float),
        gg_q=np.asarray(gg_q, dtype=float),
        gg_v=np.asarray(gg_v, dtype=float),
    )


def _draw_sequence(section: Mapping[str, Any], key: str) -> Sequence[Any]:
    values = section.get(key)
    if not isinstance(values, Sequence) or isinstance(values, (str, bytes)):
        raise ValueError(f"posterior draw {key} must be a list")
    return values


def validate_items(frequency: np.ndarray, recency: np.ndarray, tenure: np.ndarray) -> ItemValidity:
    """Check each item's RFM inputs. Items with a reason are invalid; the rest can be scored.

    Rules: frequency is a non-negative integer no larger than tenure (repeat purchase days cannot exceed the days since
    the first purchase); recency is between 0 and tenure; tenure is at most ``MAX_TENURE_DAYS``.
    """
    x = np.asarray(frequency, dtype=float)
    t_x = np.asarray(recency, dtype=float)
    big_t = np.asarray(tenure, dtype=float)
    with np.errstate(invalid="ignore"):
        not_integer = ~np.isfinite(x) | (np.mod(x, 1.0) != 0.0)
        frequency_range = ~(x >= 0) | (x > big_t)
        tenure_range = ~(big_t >= 0) | (big_t > MAX_TENURE_DAYS)
        recency_range = ~((t_x >= 0) & (t_x <= big_t))

    reasons: list[str | None] = []
    for index in range(x.shape[0]):
        if tenure_range[index]:
            reasons.append(REASON_TENURE_RANGE)
        elif recency_range[index]:
            reasons.append(REASON_RECENCY_RANGE)
        elif not_integer[index]:
            reasons.append(REASON_FREQUENCY_NOT_INTEGER)
        elif frequency_range[index]:
            reasons.append(REASON_FREQUENCY_RANGE)
        else:
            reasons.append(None)
    valid = np.array([reason is None for reason in reasons], dtype=bool)
    return ItemValidity(valid=valid, reasons=tuple(reasons))


def validate_horizon(horizon: float) -> None:
    """The horizon is one value per request. Raises ``ValueError`` outside 0..``MAX_HORIZON_DAYS``."""
    if not 0 <= horizon <= MAX_HORIZON_DAYS:
        raise ValueError(f"horizon must be between 0 and {MAX_HORIZON_DAYS} days")


def expected_purchases(
    params: BetaGeoParameters,
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    horizon: float,
) -> np.ndarray:
    """Expected number of purchase days in the next ``horizon`` days (Fader et al. 2005, eq. 10).

    NaN for items rejected by ``validate_items`` and for items whose closed form is not finite.
    """
    validate_horizon(horizon)
    validity = validate_items(frequency, recency, tenure)
    out = np.full(validity.valid.shape[0], np.nan)
    if not validity.valid.any():
        return out
    x = np.asarray(frequency, dtype=float)[validity.valid]
    t_x = np.asarray(recency, dtype=float)[validity.valid]
    big_t = np.asarray(tenure, dtype=float)[validity.valid]
    t = float(horizon)
    alpha, r, a, b = params.alpha, params.r, params.a, params.b
    c = a + b + x - 1.0
    shape = r + x

    with np.errstate(all="ignore"):
        ratio = (alpha + big_t) / (alpha + big_t + t)
        z = t / (alpha + big_t + t)
        direct = ratio**shape * hyp2f1(shape, b + x, c, z)
        pfaff = hyp2f1(shape, a - 1.0, c, -t / (alpha + big_t))
        tail = np.where(np.isfinite(direct), direct, pfaff)
        bracket = 1.0 - tail
        numerator = c / (a - 1.0) * bracket

        repeat = x > 0
        safe_x = np.where(repeat, x, 1.0)
        repeat_term = (a / (b + safe_x - 1.0)) * ((alpha + big_t) / (alpha + t_x)) ** (r + safe_x)
        denominator = 1.0 + np.where(repeat, repeat_term, 0.0)
        values = numerator / denominator
    out[validity.valid] = np.where(np.isfinite(values), values, np.nan)
    return out


def probability_alive(
    params: BetaGeoParameters,
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
) -> np.ndarray:
    """Probability that the customer is still active at the end of observation (Fader, Hardie and Lee 2008).

    NaN for items rejected by ``validate_items``.
    """
    validity = validate_items(frequency, recency, tenure)
    out = np.full(validity.valid.shape[0], np.nan)
    if not validity.valid.any():
        return out
    x = np.asarray(frequency, dtype=float)[validity.valid]
    t_x = np.asarray(recency, dtype=float)[validity.valid]
    big_t = np.asarray(tenure, dtype=float)[validity.valid]
    alpha, r, a, b = params.alpha, params.r, params.a, params.b

    with np.errstate(all="ignore"):
        safe_x = np.maximum(x, 1.0)
        log_odds_term = (r + x) * np.log((alpha + big_t) / (alpha + t_x)) + np.log(a / (b + safe_x - 1.0))
        out[validity.valid] = np.where(x == 0, 1.0, expit(-log_odds_term))
    return out


def expected_spend(
    params: GammaGammaParameters,
    frequency: np.ndarray,
    mean_repeat_value: np.ndarray,
) -> np.ndarray:
    """Expected average value of the next purchase (Fader and Hardie 2013, eq. 5).

    The individual term applies only where ``frequency`` is positive and ``mean_repeat_value`` is positive. Everywhere
    else the population mean ``v * p / (q - 1)`` is returned (see the module docstring). NaN for non-integer or
    negative frequency, and for a non-finite mean value.
    """
    x = np.asarray(frequency, dtype=float)
    m = np.asarray(mean_repeat_value, dtype=float)
    p, q, v = params.p, params.q, params.v
    population_mean = v * p / (q - 1.0)
    with np.errstate(all="ignore"):
        individual = (x > 0) & (m > 0)
        safe_x = np.where(individual, x, 0.0)
        safe_m = np.where(individual, m, 0.0)
        weight = np.where(individual, p * safe_x / (p * safe_x + q - 1.0), 0.0)
        values = (1.0 - weight) * population_mean + weight * safe_m
    invalid = ~np.isfinite(x) | (x < 0) | (np.mod(np.where(np.isfinite(x), x, 0.0), 1.0) != 0.0) | ~np.isfinite(m)
    return np.where(invalid, np.nan, values)


def is_cold_start(frequency: np.ndarray, mean_repeat_value: np.ndarray) -> np.ndarray:
    """True where spend uses the population prior: no repeat purchases or a non-positive mean repeat value."""
    x = np.asarray(frequency, dtype=float)
    m = np.asarray(mean_repeat_value, dtype=float)
    return (x == 0) | (m <= 0)


def population_prior_clv(
    bg: BetaGeoParameters,
    gg: GammaGammaParameters,
    horizon: float,
    draws: PosteriorDraws | None = None,
    level: float = 0.95,
) -> PopulationPriorClv:
    """Expected CLV for a newly acquired customer (frequency=0, recency=0, tenure=0, monetary_value=0)."""
    if not 0.0 < level < 1.0:
        raise ValueError("level must be between 0 and 1")
    frequency = np.zeros(1, dtype=float)
    recency = np.zeros(1, dtype=float)
    tenure = np.zeros(1, dtype=float)
    monetary = np.zeros(1, dtype=float)
    purchases = float(expected_purchases(bg, frequency, recency, tenure, horizon)[0])
    spend = float(expected_spend(gg, frequency, monetary)[0])
    clv = purchases * spend
    if not (np.isfinite(purchases) and np.isfinite(spend) and np.isfinite(clv)):
        raise ValueError("population prior CLV is not finite")
    low: float | None = None
    high: float | None = None
    if draws is not None:
        lows, highs = clv_interval(draws, frequency, recency, tenure, monetary, horizon, level)
        low_value = float(lows[0])
        high_value = float(highs[0])
        if not (np.isfinite(low_value) and np.isfinite(high_value)):
            raise ValueError("population prior CLV interval is not finite")
        low = low_value
        high = high_value
    return PopulationPriorClv(
        expected_purchases=purchases,
        expected_spend=spend,
        clv=clv,
        clv_low=low,
        clv_high=high,
    )


def clv_draw_values(
    draws: PosteriorDraws,
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    mean_repeat_value: np.ndarray,
    horizon: float,
) -> np.ndarray:
    """Closed-form CLV of every item at every saved posterior draw, shaped ``(draws.count, items)``.

    Each draw evaluates both closed forms for every valid item; non-finite draw values and items rejected by
    ``validate_items`` are NaN.
    """
    validate_horizon(horizon)
    x = np.asarray(frequency, dtype=float).reshape(-1)
    t_x = np.asarray(recency, dtype=float).reshape(-1)
    big_t = np.asarray(tenure, dtype=float).reshape(-1)
    m = np.asarray(mean_repeat_value, dtype=float).reshape(-1)
    size = x.shape[0]
    if not (t_x.shape[0] == big_t.shape[0] == m.shape[0] == size):
        raise ValueError("frequency, recency, tenure and mean_repeat_value must have the same length")
    values = np.full((draws.count, size), np.nan)
    if size == 0:
        return values
    validity = validate_items(x, t_x, big_t)
    if not validity.valid.any():
        return values

    valid_x = x[validity.valid]
    valid_tx = t_x[validity.valid]
    valid_t = big_t[validity.valid]
    valid_m = m[validity.valid]
    valid_values = np.empty((draws.count, valid_x.size), dtype=float)
    for index in range(draws.count):
        bg = BetaGeoParameters(
            alpha=float(draws.bg_alpha[index]),
            r=float(draws.bg_r[index]),
            a=float(draws.bg_a[index]),
            b=float(draws.bg_b[index]),
        )
        gg = GammaGammaParameters(
            p=float(draws.gg_p[index]),
            q=float(draws.gg_q[index]),
            v=float(draws.gg_v[index]),
        )
        purchases = expected_purchases(bg, valid_x, valid_tx, valid_t, horizon)
        spend = expected_spend(gg, valid_x, valid_m)
        with np.errstate(invalid="ignore"):
            valid_values[index] = np.where(np.isfinite(purchases * spend), purchases * spend, np.nan)
    values[:, validity.valid] = valid_values
    return values


def clv_interval(
    draws: PosteriorDraws,
    frequency: np.ndarray,
    recency: np.ndarray,
    tenure: np.ndarray,
    mean_repeat_value: np.ndarray,
    horizon: float,
    level: float = 0.95,
) -> tuple[np.ndarray, np.ndarray]:
    """Parameter-uncertainty interval of CLV over the saved posterior draws (pure NumPy/SciPy).

    Each draw evaluates the closed-form CLV for every item; the bounds are the (alpha/2, 1 - alpha/2) quantiles
    across draws with non-finite draw values ignored per item. Items rejected by ``validate_items`` get NaN bounds.
    """
    if not 0.0 < level < 1.0:
        raise ValueError("level must be between 0 and 1")
    values = clv_draw_values(draws, frequency, recency, tenure, mean_repeat_value, horizon)
    size = values.shape[1]
    low = np.full(size, np.nan)
    high = np.full(size, np.nan)
    if size == 0:
        return low, high
    any_finite = np.isfinite(values).any(axis=0)
    if any_finite.any():
        finite_columns = values[:, any_finite]
        quantile_low = (1.0 - level) / 2.0
        quantile_high = 1.0 - quantile_low
        low[any_finite] = np.nanquantile(finite_columns, quantile_low, axis=0)
        high[any_finite] = np.nanquantile(finite_columns, quantile_high, axis=0)
    return low, high


