"""Generate the committed contract: JSON Schemas from the Pydantic models, and sample requests with live responses.

``ml/contracts/*.schema.json`` is the source for the .NET contract tests. ``ml/contracts/samples/`` holds the requests
and the responses the live service gave for them, indexed by ``samples/index.json``. The contract test regenerates
both into a scratch directory and fails when the committed files differ.
"""

from __future__ import annotations

import json
import tempfile
from datetime import date
from pathlib import Path
from typing import Any, Final
from unittest.mock import patch

from pydantic import BaseModel

from parley_ml.serving.artifacts import load_registry
from parley_ml.serving.schemas import (
    ClvFitRequest,
    ClvFitResponse,
    ClvItem,
    ClvScoreRequest,
    ClvScoreResponse,
    ErrorBody,
    HealthResponse,
    ModelEvaluation,
    ModelsResponse,
    UpliftItem,
    UpliftScoreRequest,
    UpliftScoreResponse,
)
from parley_ml.serving.settings import ML_ROOT, ServiceSettings, ServingConfig
from parley_ml.serving.stub import write_clv_fixture, write_stub_uplift

CONTRACTS_DIR: Final = ML_ROOT / "contracts"
SAMPLES_DIR: Final = CONTRACTS_DIR / "samples"
INDEX_FILE: Final = "index.json"
SAMPLE_KEY: Final = "contract-sample-key"  # only the generator and the tests use it; it is never deployed
FLOAT_DIGITS: Final = 10
FIT_SAMPLE_FLOAT_DIGITS: Final = 4
MODEL_CONTRACTS: Final[dict[str, type[BaseModel]]] = {
    "health_response": HealthResponse,
    "models_response": ModelsResponse,
    "model_evaluation": ModelEvaluation,
    "uplift_request": UpliftScoreRequest,
    "uplift_response": UpliftScoreResponse,
    "clv_request": ClvScoreRequest,
    "clv_response": ClvScoreResponse,
    "clv_fit_request": ClvFitRequest,
    "clv_fit_response": ClvFitResponse,
    "error_response": ErrorBody,
}
ITEM_MODELS: Final[dict[str, type[BaseModel]]] = {"uplift_request": UpliftItem, "clv_request": ClvItem}
SCHEMA_SUFFIX: Final = ".schema.json"
REQUEST_ID_HEADER: Final = "X-Request-Id"
KEY_HEADER: Final = "X-Parley-Ml-Key"
BATCH_LIMIT: Final = 1000
COMPACT_ITEM_THRESHOLD: Final = 50
FIT_SAMPLE_DATE: Final = date(2026, 12, 16)
FIT_SAMPLE_ORGANIZATION: Final = "0192f5a1-0000-7000-8000-0000000000aa"
FIT_SAMPLE_CUSTOMERS: Final = 60
FIT_SAMPLE_BOOTSTRAP_REPLICATES: Final = 10


def render_schema(name: str) -> str:
    """JSON Schema text for one contract. Items of request bodies are inlined under ``$defs``."""
    model = MODEL_CONTRACTS[name]
    schema: dict[str, Any] = model.model_json_schema()
    if name in ITEM_MODELS:
        item = ITEM_MODELS[name]
        item_schema = item.model_json_schema()
        defs = dict(schema.get("$defs", {}))
        defs.update(item_schema.pop("$defs", {}))
        defs[item.__name__] = item_schema
        schema.pop("$defs", None)
        schema["$defs"] = defs
        schema["properties"]["items"] = {
            "type": "array",
            "description": f"Each element is validated as {item.__name__}; invalid elements are rejected, not the batch.",
            "items": {"$ref": f"#/$defs/{item.__name__}"},
        }
    return json.dumps(schema, indent=2, sort_keys=True, ensure_ascii=True) + "\n"


def _round_floats(value: Any, digits: int = FLOAT_DIGITS) -> Any:
    if isinstance(value, float):
        return round(value, digits)
    if isinstance(value, dict):
        return {key: _round_floats(item, digits) for key, item in value.items()}
    if isinstance(value, list):
        return [_round_floats(item, digits) for item in value]
    return value


def _features(index: int) -> dict[str, Any]:
    return {
        "recency_days": 42 + index,
        "tenure_days": 610,
        "orders_90d": 1,
        "orders_365d": 4,
        "order_count": 9,
        "value_365d": 812.5,
        "avg_order_value": 203.1,
        "has_open_deal": 0,
    }


def _uplift_item(index: int) -> dict[str, Any]:
    return {"subject_id": f"0192f5a1-0000-7000-8000-{index:012d}", "features": _features(index)}


def _clv_item(index: int) -> dict[str, Any]:
    return {
        "subject_id": f"0192f5a1-0000-7000-8000-{index:012d}",
        "features": {
            "frequency": 8,
            "recency_days_since_first": 590,
            "tenure_days": 610,
            "monetary_value": 203.1,
        },
    }


def _clv_fit_items() -> list[dict[str, Any]]:
    items = []
    for index in range(FIT_SAMPLE_CUSTOMERS):
        frequency = index % 5
        tenure = 180 + (index * 37) % 500
        recency = 0 if frequency == 0 else min(tenure, 20 + frequency * 45 + (index % 23))
        monetary = 0.0 if frequency == 0 else round(18.0 + 9.5 * (index % 11) + 2.25 * (index % 4), 2)
        items.append(
            {
                "frequency": frequency,
                "recency_days_since_first": recency,
                "tenure_days": tenure,
                "monetary_value": monetary,
            }
        )
    return items


def _request_samples(uplift_version: str, clv_version: str) -> dict[str, tuple[str, dict[str, Any], str]]:
    """Name -> (endpoint, body, headers mode). Headers mode is ``key`` or ``no_key``."""
    valid_uplift = {
        "model_version": uplift_version,
        "feature_schema_version": 1,
        "items": [_uplift_item(1), _uplift_item(2)],
    }
    partial = {
        "model_version": uplift_version,
        "feature_schema_version": 1,
        "items": [
            _uplift_item(1),
            {"subject_id": "not-a-uuid", "features": _features(2)},
            {"subject_id": "0192f5a1-0000-7000-8000-000000000003", "features": {**_features(3), "recency_days": -1}},
            _uplift_item(1),
        ],
    }
    return {
        "uplift_request_valid": ("/score/uplift", valid_uplift, "key"),
        "uplift_request_partial_rejection": ("/score/uplift", partial, "key"),
        "uplift_request_schema_mismatch": (
            "/score/uplift",
            {**valid_uplift, "feature_schema_version": 2},
            "key",
        ),
        "uplift_request_unknown_version": (
            "/score/uplift",
            {**valid_uplift, "model_version": "crm_uplift-20991231-0000000"},
            "key",
        ),
        "uplift_request_batch_too_large": (
            "/score/uplift",
            {
                "model_version": uplift_version,
                "feature_schema_version": 1,
                "items": [_uplift_item(index + 1) for index in range(BATCH_LIMIT + 1)],
            },
            "key",
        ),
        "uplift_request_unauthorized": ("/score/uplift", valid_uplift, "no_key"),
        "clv_request_valid": (
            "/score/clv",
            {
                "model_version": clv_version,
                "horizon_days": 365,
                "feature_schema_version": 1,
                "items": [_clv_item(1), _clv_item(2)],
            },
            "key",
        ),
        "clv_fit_request_valid": (
            "/fit/clv",
            {
                "organization_id": FIT_SAMPLE_ORGANIZATION,
                "horizon_days": 365,
                "bootstrap_replicates": FIT_SAMPLE_BOOTSTRAP_REPLICATES,
                "items": _clv_fit_items(),
            },
            "key",
        ),
    }


EVALUATION_SAMPLE_POINTS: Final = 21
EVALUATION_SAMPLE_VERSION: Final = "crm_uplift-20261210-abcdef0"


def _evaluation_sample() -> dict[str, Any]:
    """A deterministic, plausible evaluation body. Validated through ``ModelEvaluation`` so it can never drift."""
    shares = [index / (EVALUATION_SAMPLE_POINTS - 1) for index in range(EVALUATION_SAMPLE_POINTS)]
    qini = [
        {"share": s, "model": 0.12 * (1 - (1 - s) ** 2.2), "random": 0.06 * s, "perfect": 0.14 * min(1.0, s * 2.0)}
        for s in shares
    ]
    uplift = [
        {"share": s, "model": 0.2 - 0.14 * s, "random": 0.06, "perfect": 0.28 - 0.22 * s}
        for s in shares
    ]
    deciles = [
        {
            "decile": rank,
            "rows": 120,
            "predicted_uplift": 0.2 - 0.025 * rank,
            "true_uplift": 0.21 - 0.026 * rank,
            "observed_uplift": 0.19 - 0.024 * rank,
            "ci_low": 0.19 - 0.024 * rank - 0.07,
            "ci_high": 0.19 - 0.024 * rank + 0.07,
        }
        for rank in range(1, 11)
    ]
    body = {
        "model_version": EVALUATION_SAMPLE_VERSION,
        "learner": "t_learner",
        "split": "test",
        "rows": 1200,
        "data_kind": "semi_synthetic",
        "scenario": "product",
        "metrics": [
            {"key": "share_of_perfect_gain", "value": 0.91, "ci_low": 0.88, "ci_high": 0.94},
            {"key": "pehe", "value": 0.031, "ci_low": 0.027, "ci_high": 0.036},
            {"key": "auc_persuadable", "value": 0.74, "ci_low": None, "ci_high": None},
        ],
        "curves": {"qini": {"points": qini}, "uplift": {"points": uplift}},
        "deciles": deciles,
    }
    return _round_floats(ModelEvaluation.model_validate(body).model_dump(mode="json"))


def build_samples(workdir: Path) -> dict[str, dict[str, Any]]:
    """Write fixture models under ``workdir`` and run every sample request through the live app."""
    from fastapi.testclient import TestClient

    from parley_ml.serving.service import create_app

    models_dir = workdir / "models"
    write_stub_uplift(models_dir)
    write_clv_fixture(models_dir)
    registry = load_registry(models_dir)
    uplift_version = next(m.version for m in registry.models if m.kind == "uplift")
    clv_version = next(m.version for m in registry.models if m.kind == "clv")
    settings = ServiceSettings(
        key=SAMPLE_KEY,
        artifacts_dir=models_dir,
        org_artifacts_dir=workdir / "org_models",
        config=ServingConfig(max_batch_size=BATCH_LIMIT),
    )
    app = create_app(settings)

    outputs: dict[str, dict[str, Any]] = {}
    index: list[dict[str, Any]] = []
    with TestClient(app, raise_server_exceptions=False) as client:
        with patch("parley_ml.serving.service._training_date", return_value=FIT_SAMPLE_DATE):
            for name, (path, body, mode) in _request_samples(uplift_version, clv_version).items():
                request_id = f"sample-{name.replace('_', '-')}"  # fixed ids keep trace_id stable across regenerations
                headers = {REQUEST_ID_HEADER: request_id}
                if mode == "key":
                    headers[KEY_HEADER] = SAMPLE_KEY
                response = client.post(path, json=body, headers=headers)
                outputs[f"{name}.json"] = body
                response_name = name.replace("_request_", "_response_", 1)
                if response.status_code == 200:
                    digits = FIT_SAMPLE_FLOAT_DIGITS if response_name == "clv_fit_response_valid" else FLOAT_DIGITS
                    outputs[f"{response_name}.json"] = _round_floats(response.json(), digits)
                else:
                    response_name = f"error_{name.split('_request_', 1)[1]}"
                    outputs[f"{response_name}.json"] = response.json()
                index.append(
                    {
                        "name": name,
                        "method": "POST",
                        "path": path,
                        "request": f"{name}.json",
                        "send_key": mode == "key",
                        "expected_status": response.status_code,
                        "response": f"{response_name}.json",
                        "error_code": None if response.status_code == 200 else response.json()["code"],
                    }
                )
        health = client.get("/health")
        models = client.get("/models", headers={KEY_HEADER: SAMPLE_KEY})
        outputs["health_response.json"] = health.json()
        models_payload = models.json()
        for entry in models_payload.get("models", []):
            if entry.get("organization_id") is not None:
                entry["metrics"] = _round_floats(entry.get("metrics", {}), FIT_SAMPLE_FLOAT_DIGITS)
        outputs["models_response.json"] = _round_floats(models_payload)
    outputs["model_evaluation.json"] = _evaluation_sample()
    outputs[INDEX_FILE] = {
        "description": (
            "Sample requests and responses of the scoring contract. Each request file is sent with the "
            "header named in send_key, or without it. The response file holds what the service returned for it, "
            "with floats rounded to 10 decimals. Generated by ml/scripts/generate_contracts.py."
        ),
        "samples": index,
    }
    return outputs


def generated_files(workdir: Path) -> dict[str, str]:
    """Every committed contract file as text, keyed by its path relative to ``ml/contracts``."""
    files = {f"{name}{SCHEMA_SUFFIX}": render_schema(name) for name in MODEL_CONTRACTS}
    for name, payload in build_samples(workdir).items():
        large = len(payload.get("items", [])) > COMPACT_ITEM_THRESHOLD
        text = json.dumps(payload, indent=None if large else 2, sort_keys=True, ensure_ascii=True)
        files[f"samples/{name}"] = text + "\n"
    return files


def write_contracts(contracts_dir: Path = CONTRACTS_DIR) -> list[Path]:
    """Write every schema and sample under ``contracts_dir``. Returns the paths written."""
    with tempfile.TemporaryDirectory(prefix="parley-ml-contracts-") as scratch:
        files = generated_files(Path(scratch))
    written: list[Path] = []
    for relative, text in sorted(files.items()):
        target = contracts_dir / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(text, encoding="utf-8", newline="\n")
        written.append(target)
    return written
