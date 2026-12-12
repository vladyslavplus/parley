"""Shared fixtures of the crm_uplift generator, benchmark and product-model tests: a tiny generated export and configs that
point at it. Nothing here reads the real demo export, so the tests are fast and independent of the committed data."""

from __future__ import annotations

import json
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import Any

import numpy as np
import pandas as pd
import pytest
import yaml

from parley_ml.serving.settings import ML_ROOT
from parley_ml.uplift.learners import COMPONENTS
from parley_ml.uplift.tuned_params import tuned_params_text

CONFIGS = ML_ROOT / "configs"
TINY_CUSTOMERS = 400
# Learner specs of the tiny product model: S, T, X, DR, ensemble and a calibrated S (every write path of the artifacts).
TINY_DEMO_LEARNERS = ("s_learner", "t_learner", "x_learner", "dr_learner", "ensemble", "s_learner_isotonic")


def write_tiny_export(root: Path, customers: int = TINY_CUSTOMERS, seed: int = 7) -> Path:
    """Two years of random orders for ``customers`` customers in the demo export layout."""
    export = root / "demo_export"
    export.mkdir(parents=True)
    rng = np.random.default_rng(seed)
    start = datetime(2010, 1, 1, tzinfo=UTC)
    rows = []
    for index in range(customers):
        customer = str(10_000 + index)
        for order in range(int(rng.integers(0, 16))):
            moment = start + timedelta(seconds=int(rng.integers(0, 2 * 365 * 86_400)))
            cancelled = bool(rng.random() < 0.1)
            amount = round(float(rng.uniform(5.0, 300.0)), 2)
            rows.append(
                {
                    "invoice_no": f"{index:04d}-{order:03d}",
                    "customer_id": customer,
                    "ordered_at": moment.strftime("%Y-%m-%dT%H:%M:%SZ"),
                    "total_amount": -amount if cancelled else amount,
                    "currency": "GBP",
                    "line_count": 1,
                    "is_cancellation": int(cancelled),
                }
            )
    pd.DataFrame(rows).to_csv(export / "orders.csv.gz", index=False, compression="gzip")
    pd.DataFrame({"customer_id": [str(10_000 + i) for i in range(customers)], "country_iso2": "GB"}).to_csv(
        export / "contacts.csv.gz", index=False, compression="gzip"
    )
    (export / "manifest.json").write_text(json.dumps({"format_version": 1}), encoding="utf-8")
    return export


def _dump(path: Path, raw: dict[str, Any]) -> Path:
    path.write_text(yaml.safe_dump(raw, sort_keys=False), encoding="utf-8")
    return path


def tiny_generator_config(root: Path, export: Path) -> Path:
    raw: dict[str, Any] = yaml.safe_load((CONFIGS / "crm_uplift_generator.yaml").read_text(encoding="utf-8"))
    raw["data"]["demo_export_dir"] = str(export)
    raw["data"]["generated_dir"] = str(root / "generated")
    raw["baseline"]["rounds"] = 30
    raw["baseline"]["xgboost"]["nthread"] = 2
    return _dump(root / "generator.yaml", raw)


def tiny_benchmark_config(root: Path, generator: Path) -> Path:
    raw: dict[str, Any] = yaml.safe_load((CONFIGS / "crm_uplift_benchmark.yaml").read_text(encoding="utf-8"))
    raw["generator_config"] = str(generator)
    raw["protocol"]["folds"] = 3
    raw["protocol"]["repeats"] = 2
    raw["evaluation"]["bootstrap_replicates"] = 20
    raw["learners"]["max_rounds"] = 40
    raw["learners"]["early_stopping_rounds"] = 5
    raw["parallel"].update({"workers": 2, "nthread": 1})
    raw["output"] = {
        "scenarios_dir": str(root / "benchmark"),
        "results_md": str(root / "benchmark.md"),
        "results_csv": str(root / "benchmark.csv"),
        "log": str(root / "benchmark.log"),
        "test_access": str(root / "benchmark_access.json"),
    }
    return _dump(root / "benchmark_config.yaml", raw)


def tiny_tuned_params(root: Path) -> Path:
    """A frozen tuned-parameters file for every component, with two overrides so the tuned path is exercised."""
    components = {name: {"max_depth": 2, "eta": 0.3} for name in COMPONENTS}
    path = root / "tuned_params.yaml"
    path.write_text(tuned_params_text(components, "0" * 64), encoding="utf-8", newline="\n")
    return path


def tiny_learners_benchmark_config(root: Path, generator: Path, tuned: Path) -> Path:
    raw: dict[str, Any] = yaml.safe_load((CONFIGS / "crm_uplift_learners_benchmark.yaml").read_text(encoding="utf-8"))
    raw["generator_config"] = str(generator)
    raw["tuned_params"] = str(tuned)
    raw["protocol"]["folds"] = 3
    raw["protocol"]["repeats"] = 2
    raw["evaluation"]["bootstrap_replicates"] = 20
    raw["learners"]["max_rounds"] = 40
    raw["learners"]["early_stopping_rounds"] = 5
    raw["parallel"].update({"workers": 2, "nthread": 1})
    raw["output"] = {
        "scenarios_dir": str(root / "learners_benchmark"),
        "results_md": str(root / "learners_benchmark.md"),
        "results_csv": str(root / "learners_benchmark.csv"),
        "log": str(root / "learners_benchmark.log"),
        "test_access": str(root / "learners_benchmark_access.json"),
    }
    return _dump(root / "learners_benchmark_config.yaml", raw)


def tiny_demo_config(root: Path, benchmark: Path) -> Path:
    raw: dict[str, Any] = yaml.safe_load((CONFIGS / "crm_uplift_demo.yaml").read_text(encoding="utf-8"))
    raw["benchmark_config"] = str(benchmark)
    raw["model"]["learners"] = [item for item in raw["model"]["learners"] if item["id"] in TINY_DEMO_LEARNERS]
    raw["model"]["nthread"] = 2
    raw["evaluation"]["bootstrap_replicates"] = 20
    raw["evaluation"]["random_reference_draws"] = 5
    raw["artifact"]["root"] = str(root / "models")
    raw["artifact"]["results_md"] = str(root / "report_{learner}.md")
    raw["artifact"]["test_access"] = str(root / "test_access_{learner}.json")
    return _dump(root / "demo.yaml", raw)


@pytest.fixture(scope="session")
def tiny_setup(tmp_path_factory: pytest.TempPathFactory) -> dict[str, Path]:
    root = tmp_path_factory.mktemp("crm_uplift")
    export = write_tiny_export(root)
    generator = tiny_generator_config(root, export)
    benchmark = tiny_benchmark_config(root, generator)
    tuned = tiny_tuned_params(root)
    learners_benchmark = tiny_learners_benchmark_config(root, generator, tuned)
    demo = tiny_demo_config(root, learners_benchmark)
    return {
        "root": root,
        "export": export,
        "generator": generator,
        "benchmark": benchmark,
        "tuned": tuned,
        "learners_benchmark": learners_benchmark,
        "demo": demo,
    }
