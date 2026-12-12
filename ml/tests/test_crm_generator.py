"""crm_uplift generator: monthly panel rules, effect families hit their ATE and heterogeneity targets, the coupling keeps
the expected treated outcome, arms follow the holdout rule, scenarios are deterministic."""

from __future__ import annotations

from dataclasses import replace
from pathlib import Path

import numpy as np
import pandas as pd
import pytest
from scipy.special import expit, logit

from parley_ml.experiments.holdout import assign_arm
from parley_ml.uplift.crm_generator import (
    FAMILIES,
    PRODUCT_SCENARIO,
    Cell,
    GeneratorBase,
    GeneratorConfig,
    build_scenario,
    check_scenario,
    couple_outcomes,
    fit_shape,
    load_generator_config,
    load_or_build_base,
    scenario_name,
    shape_values,
    solve_effect,
    true_segments,
    with_outcomes,
)
from parley_ml.uplift.crm_panel import PanelSettings, load_demo_orders, snapshot_instants
from parley_ml.serving.settings import ML_ROOT


@pytest.fixture(scope="module")
def generator(tiny_setup: dict[str, Path]) -> GeneratorConfig:
    return load_generator_config(tiny_setup["generator"])


@pytest.fixture(scope="module")
def base(generator: GeneratorConfig) -> GeneratorBase:
    return load_or_build_base(generator)


def test_the_real_config_has_the_pre_registered_grid_and_a_product_cell_in_it() -> None:
    config = load_generator_config(ML_ROOT / "configs" / "crm_uplift_generator.yaml")

    assert len(config.cells()) == 5 * 2 * 2 * 2 * 2
    assert config.product in config.cells()
    assert config.product == Cell("mixed_sign", 0.03, "high", 0.50, "all")
    assert scenario_name(config.product, config) == PRODUCT_SCENARIO
    assert len({cell.cell_id for cell in config.cells()}) == 80


def test_snapshots_are_monthly_from_enough_history_to_a_complete_outcome_window(
    tiny_setup: dict[str, Path], generator: GeneratorConfig
) -> None:
    orders = load_demo_orders(tiny_setup["export"])
    instants = snapshot_instants(orders, generator.panel)

    assert instants[0] >= orders["ordered_at"].min().normalize() + pd.Timedelta(days=generator.panel.min_history_days)
    assert all(moment.day == 1 and moment.hour == 0 for moment in instants)
    assert all(later - earlier >= pd.Timedelta(days=28) for earlier, later in zip(instants, instants[1:], strict=False))
    assert instants[-1] + pd.Timedelta(days=generator.panel.outcome_window_days) <= orders["ordered_at"].max()
    assert instants[-1] + pd.DateOffset(months=1) + pd.Timedelta(days=generator.panel.outcome_window_days) > orders[
        "ordered_at"
    ].max()
    with pytest.raises(ValueError, match="no snapshot"):
        snapshot_instants(orders, PanelSettings(min_history_days=10_000, outcome_window_days=30, step_months=1))


def test_the_baseline_is_out_of_fold_and_the_panel_is_real_data(base: GeneratorBase, generator: GeneratorConfig) -> None:
    panel = base.panel

    assert set(panel["y0"]) == {0, 1}
    assert panel["p0"].between(generator.baseline.clip_low, generator.baseline.clip_high).all()
    assert not panel.duplicated(["customer_ref", "t0"]).any()
    assert base.metadata["baseline"]["rows"] == len(panel)
    assert 0.0 <= base.metadata["baseline"]["auc"] <= 1.0
    assert set(base.metadata["standardization"]["constants"]) == set(generator.effect_features)
    assert np.abs(base.z).max() <= generator.z_clip + 1e-9


@pytest.mark.parametrize("family", FAMILIES)
@pytest.mark.parametrize(("ate", "heterogeneity"), [(0.01, 1.0), (0.03, 2.0)])
def test_every_family_hits_its_ate_and_heterogeneity_targets(
    family: str, ate: float, heterogeneity: float, generator: GeneratorConfig
) -> None:
    rng = np.random.default_rng(11)
    z = np.clip(rng.normal(size=(6000, len(generator.effect_features))), -3, 3)
    p0 = np.clip(expit(rng.normal(-1.7, 1.0, 6000)), 0.005, 0.95)
    shape = fit_shape(family, generator.families[family], z, np.random.default_rng(5))
    score = shape_values(shape, z)
    assert score.mean() == pytest.approx(0.0, abs=1e-9)
    assert score.std() == pytest.approx(1.0)

    intercept, scale = solve_effect(p0, score, ate, heterogeneity)
    tau = expit(logit(p0) + intercept + scale * score) - p0

    assert tau.mean() == pytest.approx(ate, abs=generator.ate_tolerance)
    assert tau.std() / ate == pytest.approx(heterogeneity, rel=generator.heterogeneity_tolerance)


def test_the_families_differ_in_structure(generator: GeneratorConfig) -> None:
    rng = np.random.default_rng(3)
    z = rng.normal(size=(4000, len(generator.effect_features)))
    shapes = {name: fit_shape(name, generator.families[name], z, np.random.default_rng(9)) for name in FAMILIES}

    assert np.count_nonzero(shapes["sparse"]["weights"]) == generator.families["sparse"]["features"]
    assert len(shapes["interaction"]["pairs"]) == generator.families["interaction"]["pairs"]
    assert {term["shape"] for term in shapes["nonlinear"]["terms"]} <= set(generator.families["nonlinear"]["shapes"])
    negative = shape_values(shapes["mixed_sign"], z) < 0
    assert negative.mean() == pytest.approx(generator.families["mixed_sign"]["negative_region_share"], abs=0.05)


def test_a_scenario_is_deterministic_meets_its_targets_and_has_a_negative_region_when_mixed(
    base: GeneratorBase, generator: GeneratorConfig
) -> None:
    cell = generator.product
    first = build_scenario(base, generator, cell)
    second = build_scenario(base, generator, cell)

    pd.testing.assert_frame_equal(first.frame, second.frame)
    assert first.effect == second.effect
    check = check_scenario(first, generator)
    assert check["ate_met"] and check["heterogeneity_met"]
    assert check["negative_share"] > 0.05
    assert (first.frame["tau"] == first.frame["p1"] - first.frame["p0"]).all()
    assert first.effect["scenario"] == PRODUCT_SCENARIO


def test_a_half_sample_keeps_whole_customers_and_the_arms_follow_the_holdout_rule(
    base: GeneratorBase, generator: GeneratorConfig
) -> None:
    cell = Cell("linear", 0.03, "high", 0.15, "half")
    scenario = build_scenario(base, generator, cell)
    frame = scenario.frame
    kept = set(frame["customer_ref"])
    full = base.panel[base.panel["customer_ref"].isin(kept)]

    assert 0.4 < len(kept) / base.panel["customer_ref"].nunique() < 0.6
    assert len(frame) == len(full)
    seed = f"crm-uplift-generator-{cell.cell_id}"
    expected = [
        0 if assign_arm(f"{seed}-{moment:%Y-%m-%d}", contact, 1500) == "holdout" else 1
        for contact, moment in zip(frame["contact_id"], frame["t0"], strict=True)
    ]
    assert frame["arm"].tolist() == expected
    assert abs((frame["arm"] == 0).mean() - 0.15) < 0.05


def test_the_coupling_keeps_the_expected_treated_outcome_and_the_direction_of_the_effect() -> None:
    rng = np.random.default_rng(1)
    size = 600_000
    p0 = rng.uniform(0.02, 0.9, size)
    p1 = np.clip(p0 + rng.normal(0.0, 0.15, size), 0.01, 0.99)
    y0 = (rng.random(size) < p0).astype(int)

    y1 = couple_outcomes(y0, p0, p1, rng.random(size))

    for low, high in [(0.0, 0.2), (0.2, 0.5), (0.5, 0.9)]:
        band = (p0 >= low) & (p0 < high)
        assert y1[band].mean() == pytest.approx(p1[band].mean(), abs=0.01)
    assert not np.any((p1 >= p0) & (y1 < y0))  # a positive effect only adds purchases
    assert not np.any((p1 < p0) & (y1 > y0))  # a negative effect only removes them


def test_outcomes_depend_on_the_outcome_seed_and_the_observed_outcome_follows_the_arm(
    base: GeneratorBase, generator: GeneratorConfig
) -> None:
    scenario = build_scenario(base, generator, generator.product)

    first = with_outcomes(scenario, 1)
    again = with_outcomes(scenario, 1)
    other = with_outcomes(scenario, 2)

    pd.testing.assert_frame_equal(first, again)
    assert not first["y1"].equals(other["y1"])
    assert first["y0"].equals(other["y0"])
    treated = first["arm"] == 1
    assert (first.loc[treated, "outcome"] == first.loc[treated, "y1"]).all()
    assert (first.loc[~treated, "outcome"] == first.loc[~treated, "y0"]).all()


def test_true_labels_follow_the_configured_thresholds(generator: GeneratorConfig) -> None:
    labels = generator.labels
    tau = np.array([-0.5, 0.0, 0.0, 0.2])
    p0 = np.array([0.9, 0.9, 0.1, 0.9])

    segments = true_segments(tau, p0, labels)

    assert segments.tolist() == ["do_not_disturb", "sure_thing", "lost_cause", "persuadable"]


def test_a_replicate_seed_base_redraws_the_effects_but_keeps_the_arms_and_the_real_outcome(
    base: GeneratorBase, generator: GeneratorConfig
) -> None:
    """The tuning replicate changes only the seed base and the outcome seed. Documents that the arm assignment and the real
    Y0 of a cell stay shared with the evaluation cells, and that the true effect is redrawn."""
    cell = Cell("linear", 0.03, "high", 0.50, "all")
    replicate = replace(generator, seed_base=generator.seed_base + 1)
    evaluation = build_scenario(base, generator, cell).frame
    tuning = build_scenario(base, replicate, cell).frame

    assert tuning["arm"].tolist() == evaluation["arm"].tolist()
    assert tuning["y0"].equals(evaluation["y0"])
    assert tuning["customer_ref"].equals(evaluation["customer_ref"])
    assert not np.allclose(tuning["tau"], evaluation["tau"])
