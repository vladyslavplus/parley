"""Scoring service contract: auth on every score and model endpoint, every error code, partial rejection, artifact
checksums, log privacy and the committed contract files. Runs on CPU with a small synthetic stub; no data is needed."""

from __future__ import annotations

import json
import logging
import shutil
import uuid
from collections.abc import Iterator
from pathlib import Path
from typing import Any

import jsonschema
import numpy as np
import pytest
import xgboost as xgb
from fastapi.testclient import TestClient

from parley_ml.datasets.checksums import sha256_file
from parley_ml.serving.artifacts import (
    CODE_CHECKSUM_MISMATCH,
    CODE_FEATURE_ORDER_MISMATCH,
    CODE_FILE_MISSING,
    CODE_LOAD_FAILED,
    CODE_MANIFEST_INVALID,
    CODE_PROVENANCE_NOT_SERVED,
    CODE_SCHEMA_UNSUPPORTED,
    EVALUATION_FILE,
    MANIFEST_FILE,
    UPLIFT_CONTROL_FILE,
    UPLIFT_LEARNER_S,
    UPLIFT_LEARNER_T,
    UPLIFT_MODEL_FILE,
    UPLIFT_TREATED_FILE,
    load_registry,
)
from parley_ml.serving.contracts import CONTRACTS_DIR, MODEL_CONTRACTS, SAMPLES_DIR, generated_files, render_schema
from parley_ml.serving.schemas import (
    ClvFitResponse,
    ClvScoreResponse,
    ErrorBody,
    HealthResponse,
    ModelEvaluation,
    ModelsResponse,
    UpliftFeatures,
    UpliftScoreResponse,
)
from parley_ml.serving.scoring import UPLIFT_FEATURE_ORDER, feature_matrix
from parley_ml.serving.service import create_app
from parley_ml.serving.settings import ServiceSettings, ServingConfig, load_serving_config, load_settings
from parley_ml.serving.stub import STUB_RULES, stub_version, write_clv_fixture, write_stub_into, write_stub_uplift

KEY = "test-key-not-a-secret"
KEY_HEADER = {"X-Parley-Ml-Key": KEY}
SUBJECT = "0192f5a1-0000-7000-8000-000000000001"
FEATURES = {
    "recency_days": 42,
    "tenure_days": 610,
    "orders_90d": 1,
    "orders_365d": 4,
    "order_count": 9,
    "value_365d": 812.5,
    "avg_order_value": 203.1,
    "has_open_deal": 0,
}
CLV_FEATURES = {"frequency": 8, "recency_days_since_first": 590, "tenure_days": 610, "monetary_value": 203.1}
SEGMENTS = {"persuadable", "sure_thing", "lost_cause", "do_not_disturb"}


@pytest.fixture(scope="module")
def stub_root(tmp_path_factory: pytest.TempPathFactory) -> Path:
    root = tmp_path_factory.mktemp("models")
    write_stub_uplift(root)
    write_clv_fixture(root)
    return root


def _client(root: Path, max_batch: int = 1000) -> TestClient:
    settings = ServiceSettings(key=KEY, artifacts_dir=root, config=ServingConfig(max_batch_size=max_batch))
    return TestClient(create_app(settings), raise_server_exceptions=False)


@pytest.fixture
def client(stub_root: Path) -> Iterator[TestClient]:
    with _client(stub_root) as test_client:
        yield test_client


def _item(subject: str = SUBJECT, **feature_changes: Any) -> dict[str, Any]:
    return {"subject_id": subject, "features": {**FEATURES, **feature_changes}}


def _uplift_body(items: list[Any], version: str | None = None, schema: int = 1) -> dict[str, Any]:
    return {"model_version": version, "feature_schema_version": schema, "items": items}


def _clv_body(items: list[Any], horizon: int = 365, version: str | None = None) -> dict[str, Any]:
    return {"model_version": version, "horizon_days": horizon, "feature_schema_version": 1, "items": items}


def _clv_item(subject: str = SUBJECT, **feature_changes: Any) -> dict[str, Any]:
    return {"subject_id": subject, "features": {**CLV_FEATURES, **feature_changes}}


def _uplift_version(stub_root: Path) -> str:
    return next(m.version for m in load_registry(stub_root).models if m.kind == "uplift")


def _clv_version(stub_root: Path) -> str:
    return next(m.version for m in load_registry(stub_root).models if m.kind == "clv")


def _committed_schema(name: str) -> dict[str, Any]:
    return json.loads((CONTRACTS_DIR / f"{name}.schema.json").read_text(encoding="utf-8"))


# Auth ------------------------------------------------------------------------------------------------------------


def test_health_is_open_and_reveals_only_counts(client: TestClient) -> None:
    response = client.get("/health")

    assert response.status_code == 200
    assert set(response.json()) == {"status", "models_loaded"}
    assert response.json() == {"status": "ok", "models_loaded": 2}


@pytest.mark.parametrize(
    ("method", "path", "body"),
    [
        ("GET", "/models", None),
        ("POST", "/score/uplift", {"not": "a valid body"}),
        ("POST", "/score/clv", {"not": "a valid body"}),
        ("POST", "/fit/clv", {"not": "a valid body"}),
    ],
)
def test_every_score_and_model_endpoint_needs_the_key_before_the_body_is_read(
    client: TestClient, method: str, path: str, body: Any
) -> None:
    missing = client.request(method, path, json=body)
    wrong = client.request(method, path, json=body, headers={"X-Parley-Ml-Key": "wrong"})

    for response in (missing, wrong):
        assert response.status_code == 401
        assert response.json()["code"] == "ml.auth.invalid_key"
        assert "trace_id" in response.json()


def test_the_key_is_required_to_start_the_service(tmp_path: Path) -> None:
    with pytest.raises(RuntimeError, match="PARLEY_ML_KEY"):
        load_settings({})
    with pytest.raises(RuntimeError, match="PARLEY_ML_KEY"):
        load_settings({"PARLEY_ML_KEY": "   "})
    settings = load_settings({"PARLEY_ML_KEY": KEY, "PARLEY_ML_ARTIFACTS_DIR": str(tmp_path)})
    assert settings.key == KEY
    assert settings.artifacts_dir == tmp_path


def test_models_lists_the_stub_with_provenance(client: TestClient, stub_root: Path) -> None:
    response = client.get("/models", headers=KEY_HEADER)

    assert response.status_code == 200
    models = {entry["kind"]: entry for entry in response.json()["models"]}
    assert models["uplift"]["version"] == _uplift_version(stub_root)
    assert models["uplift"]["provenance"] == "stub"
    assert models["uplift"]["status"] == "available"
    assert models["uplift"]["error_code"] is None
    assert models["uplift"]["feature_schema_version"] == 1
    assert models["uplift"]["learner"] == UPLIFT_LEARNER_S
    assert models["uplift"]["is_default"] is True
    assert models["clv"]["learner"] is None
    assert models["clv"]["is_default"] is True
    assert models["clv"]["organization_id"] is None
    ModelsResponse.model_validate(response.json())


def test_models_publishes_the_segment_rules_of_an_uplift_artifact_and_none_for_clv(client: TestClient) -> None:
    response = client.get("/models", headers=KEY_HEADER)

    assert response.status_code == 200
    models = {entry["kind"]: entry for entry in response.json()["models"]}
    assert models["uplift"]["segment_rules"] == STUB_RULES
    assert models["clv"]["segment_rules"] is None
    ModelsResponse.model_validate(response.json())
    jsonschema.validate(response.json(), _committed_schema("models_response"))


def test_models_reads_the_segment_rules_from_the_manifest(stub_root: Path, tmp_path: Path) -> None:
    root = tmp_path / "models"
    shutil.copytree(stub_root, root)
    uplift_dir = next(path for path in root.iterdir() if path.name.startswith("crm_uplift-"))
    manifest = json.loads((uplift_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["segment_rules"] = {
        "do_not_disturb_uplift_below": -1.0,
        "persuadable_uplift_at_least": 0.1,
        "sure_thing_control_rate_at_least": 0.35,
    }
    (uplift_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    with _client(root) as test_client:
        models = {entry["kind"]: entry for entry in test_client.get("/models", headers=KEY_HEADER).json()["models"]}

    assert models["uplift"]["segment_rules"] == manifest["segment_rules"]


# Uplift scoring --------------------------------------------------------------------------------------------------


def test_uplift_scores_a_valid_batch_with_provenance(client: TestClient, stub_root: Path) -> None:
    body = _uplift_body([_item(), _item("0192f5a1-0000-7000-8000-000000000002", recency_days=300)])

    response = client.post("/score/uplift", json=body, headers=KEY_HEADER)

    assert response.status_code == 200
    payload = response.json()
    UpliftScoreResponse.model_validate(payload)
    assert payload["model_name"] == "crm_uplift"
    assert payload["model_version"] == _uplift_version(stub_root)
    assert payload["provenance"] == "stub"
    assert payload["rejected"] == []
    assert [score["subject_id"] for score in payload["scores"]] == [SUBJECT, "0192f5a1-0000-7000-8000-000000000002"]
    for score in payload["scores"]:
        assert score["uplift"] == pytest.approx(score["p_treated"] - score["p_control"], abs=1e-12)
        assert score["segment"] in SEGMENTS


def test_omitted_model_version_uses_the_default(client: TestClient, stub_root: Path) -> None:
    response = client.post("/score/uplift", json=_uplift_body([_item()]), headers=KEY_HEADER)

    assert response.status_code == 200
    assert response.json()["model_version"] == _uplift_version(stub_root) == stub_version()


def test_invalid_items_are_rejected_one_by_one_and_the_rest_are_scored(client: TestClient) -> None:
    body = _uplift_body(
        [
            _item(),
            {"subject_id": "not-a-uuid", "features": FEATURES},
            _item("0192f5a1-0000-7000-8000-000000000003", recency_days=-1),
            _item("0192f5a1-0000-7000-8000-000000000004", value_365d=123456.789),
            "not an object",
            _item(),
        ]
    )
    # 1e400 parses to infinity; the service must reject it as a non-finite feature, not score it.
    raw = json.dumps(body).replace("123456.789", "1e400")

    response = client.post(
        "/score/uplift", content=raw, headers={**KEY_HEADER, "Content-Type": "application/json"}
    )

    assert response.status_code == 200
    payload = response.json()
    assert [score["subject_id"] for score in payload["scores"]] == [SUBJECT]
    codes = [entry["code"] for entry in payload["rejected"]]
    assert codes == [
        "ml.request.invalid_subject_id",
        "ml.request.invalid_features",
        "ml.request.invalid_features",
        "ml.request.invalid_features",
        "ml.request.duplicate_subject",
    ]
    assert payload["rejected"][0]["subject_id"] == "not-a-uuid"
    assert payload["rejected"][4]["subject_id"] == SUBJECT


def test_schema_mismatch_is_a_409_and_never_substituted(client: TestClient) -> None:
    response = client.post("/score/uplift", json=_uplift_body([_item()], schema=2), headers=KEY_HEADER)

    assert response.status_code == 409
    assert response.json()["code"] == "ml.score.feature_schema_mismatch"


def test_unknown_version_is_a_404_and_never_substituted(client: TestClient) -> None:
    response = client.post(
        "/score/uplift", json=_uplift_body([_item()], version="crm_uplift-20991231-0000000"), headers=KEY_HEADER
    )

    assert response.status_code == 404
    assert response.json()["code"] == "ml.score.unknown_model_version"


def test_a_clv_version_sent_to_the_uplift_endpoint_is_unknown(client: TestClient, stub_root: Path) -> None:
    response = client.post(
        "/score/uplift", json=_uplift_body([_item()], version=_clv_version(stub_root)), headers=KEY_HEADER
    )

    assert response.status_code == 404
    assert response.json()["code"] == "ml.score.unknown_model_version"


def test_batch_limit_is_enforced_and_the_limit_itself_is_allowed(stub_root: Path) -> None:
    with _client(stub_root, max_batch=2) as small:
        at_limit = small.post("/score/uplift", json=_uplift_body([_item(), _item(str(uuid.uuid4()))]), headers=KEY_HEADER)
        over = small.post(
            "/score/uplift",
            json=_uplift_body([_item(str(uuid.UUID(int=n + 1))) for n in range(3)]),
            headers=KEY_HEADER,
        )

    assert at_limit.status_code == 200
    assert over.status_code == 413
    assert over.json()["code"] == "ml.request.batch_too_large"


def test_a_malformed_body_is_a_422_without_echoing_values(client: TestClient) -> None:
    response = client.post(
        "/score/uplift", json={"feature_schema_version": "secret-value-9931", "items": []}, headers=KEY_HEADER
    )

    assert response.status_code == 422
    assert response.json()["code"] == "ml.request.invalid"
    assert "secret-value-9931" not in response.text


def test_an_empty_batch_is_scored_as_an_empty_list(client: TestClient) -> None:
    response = client.post("/score/uplift", json=_uplift_body([]), headers=KEY_HEADER)

    assert response.status_code == 200
    assert response.json()["scores"] == []


# CLV scoring -----------------------------------------------------------------------------------------------------


def test_clv_scores_with_closed_forms_and_provenance(client: TestClient, stub_root: Path) -> None:
    body = _clv_body([_clv_item(), _clv_item("0192f5a1-0000-7000-8000-000000000002", frequency=0, monetary_value=0.0)])

    response = client.post("/score/clv", json=body, headers=KEY_HEADER)

    assert response.status_code == 200
    payload = response.json()
    ClvScoreResponse.model_validate(payload)
    assert payload["model_version"] == _clv_version(stub_root)
    assert payload["provenance"] == "stub"
    first, second = payload["scores"]
    assert first["clv"] == pytest.approx(first["expected_purchases"] * first["expected_avg_value"], rel=1e-9)
    assert 0.0 <= first["p_alive"] <= 1.0
    assert first["horizon_days"] == 365
    assert first["is_cold_start"] is False
    assert first["clv_low"] is not None and first["clv_high"] is not None
    assert 0.0 <= first["clv_low"] <= first["clv"] <= first["clv_high"]
    assert second["is_cold_start"] is True
    assert second["expected_avg_value"] > 0.0
    assert second["clv_low"] is not None and second["clv_high"] is not None
    assert 0.0 <= second["clv_low"] <= second["clv_high"]


def test_clv_rejects_items_outside_the_model_domain_with_a_reason(client: TestClient) -> None:
    body = _clv_body([_clv_item(), _clv_item("0192f5a1-0000-7000-8000-000000000002", recency_days_since_first=700)])

    response = client.post("/score/clv", json=body, headers=KEY_HEADER)

    assert response.status_code == 200
    payload = response.json()
    assert len(payload["scores"]) == 1
    assert payload["rejected"] == [
        {
            "subject_id": "0192f5a1-0000-7000-8000-000000000002",
            "code": "ml.request.outside_model_domain",
            "detail": "recency_out_of_range",
        }
    ]


def test_clv_horizon_outside_the_range_is_a_422(client: TestClient) -> None:
    response = client.post("/score/clv", json=_clv_body([_clv_item()], horizon=3651), headers=KEY_HEADER)

    assert response.status_code == 422
    assert response.json()["code"] == "ml.request.invalid"


def test_clv_without_an_available_model_is_a_404(stub_root: Path, tmp_path: Path) -> None:
    write_stub_uplift(tmp_path)
    with _client(tmp_path) as only_uplift:
        response = only_uplift.post("/score/clv", json=_clv_body([_clv_item()]), headers=KEY_HEADER)

    assert response.status_code == 404
    assert response.json()["code"] == "ml.score.unknown_model_version"


# Per-organization CLV fit and serving -----------------------------------------------------------------------------

ORG_A = "0192f5a1-0000-7000-8000-0000000000a1"
ORG_B = "0192f5a1-0000-7000-8000-0000000000a2"


def _fit_items(count: int = 60, repeat_count: int | None = None) -> list[dict[str, Any]]:
    items = []
    for index in range(count):
        frequency = index % 5 if repeat_count is None else (1 if index < repeat_count else 0)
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


def _fit_body(organization_id: str = ORG_A, items: list[dict[str, Any]] | None = None) -> dict[str, Any]:
    return {
        "organization_id": organization_id,
        "horizon_days": 365,
        "bootstrap_replicates": 10,
        "items": items if items is not None else _fit_items(),
    }


def test_clv_fit_rejects_insufficient_data(tmp_path: Path) -> None:
    root = tmp_path / "models"
    write_stub_uplift(root)
    write_clv_fixture(root)
    with _client(root) as test_client:
        too_few_customers = test_client.post(
            "/fit/clv", json=_fit_body(items=_fit_items(count=20)), headers=KEY_HEADER
        )
        too_few_repeat = test_client.post(
            "/fit/clv", json=_fit_body(items=_fit_items(count=60, repeat_count=10)), headers=KEY_HEADER
        )

    assert too_few_customers.status_code == 422
    assert too_few_customers.json()["code"] == "ml.clv_fit.insufficient_data"
    assert too_few_repeat.status_code == 422
    assert too_few_repeat.json()["code"] == "ml.clv_fit.insufficient_data"


def test_clv_fit_writes_an_org_scoped_model_and_enforces_tenant_isolation(tmp_path: Path) -> None:
    root = tmp_path / "models"
    write_stub_uplift(root)
    write_clv_fixture(root)
    org_dir = tmp_path / "org_models"
    settings = ServiceSettings(
        key=KEY,
        artifacts_dir=root,
        org_artifacts_dir=org_dir,
        config=ServingConfig(max_batch_size=1000),
    )
    with TestClient(create_app(settings), raise_server_exceptions=False) as test_client:
        platform_models = test_client.get("/models", headers=KEY_HEADER).json()["models"]
        platform_clv = next(m for m in platform_models if m["kind"] == "clv")
        assert platform_clv["is_default"] is True and platform_clv["organization_id"] is None

        response = test_client.post("/fit/clv", json=_fit_body(), headers=KEY_HEADER)

        assert response.status_code == 200, response.text
        payload = ClvFitResponse.model_validate(response.json())
        model = payload.model
        assert model.organization_id == ORG_A
        assert model.provenance == "org_orders"
        assert model.kind == "clv"
        assert model.is_default is False
        assert model.version.startswith("clv_bgnbd_gg-org-0192f5a1-")
        assert len(model.version) <= 64
        artifact_dir = org_dir / model.version
        assert (artifact_dir / MANIFEST_FILE).exists()
        assert (artifact_dir / "parameters.json").exists()
        parameters = json.loads((artifact_dir / "parameters.json").read_text(encoding="utf-8"))
        assert parameters["posterior_draws"]["method"] == "bootstrap"
        assert parameters["posterior_draws"]["count"] == payload.diagnostics.bootstrap_replicates_succeeded

        listed = test_client.get("/models", headers=KEY_HEADER).json()["models"]
        assert len([m for m in listed if m["organization_id"] == ORG_A]) == 1
        defaults = [m for m in listed if m["kind"] == "clv" and m["is_default"]]
        assert len(defaults) == 1 and defaults[0]["organization_id"] is None

        score_body = {
            "model_version": model.version,
            "horizon_days": 365,
            "feature_schema_version": 1,
            "organization_id": ORG_A,
            "items": [
                _clv_item(),
                _clv_item("0192f5a1-0000-7000-8000-000000000002", frequency=0, monetary_value=0.0),
            ],
        }
        scored = test_client.post("/score/clv", json=score_body, headers=KEY_HEADER)
        assert scored.status_code == 200, scored.text
        scores = scored.json()["scores"]
        assert scores[0]["is_cold_start"] is False
        assert scores[0]["clv_low"] is not None and scores[0]["clv_high"] is not None
        assert scores[0]["clv_low"] <= scores[0]["clv"] <= scores[0]["clv_high"]
        assert scores[1]["is_cold_start"] is True

        platform = test_client.post(
            "/score/clv",
            json={**_clv_body([_clv_item()]), "organization_id": ORG_A},
            headers=KEY_HEADER,
        )
        missing_org = {key: value for key, value in score_body.items() if key != "organization_id"}
        wrong_org = {**score_body, "organization_id": ORG_B}
        denied_missing = test_client.post("/score/clv", json=missing_org, headers=KEY_HEADER)
        denied_wrong = test_client.post("/score/clv", json=wrong_org, headers=KEY_HEADER)

    for denied in (denied_missing, denied_wrong):
        assert denied.status_code == 404
        assert denied.json()["code"] == "ml.score.unknown_model_version"
    assert platform.status_code == 200
    assert platform.json()["model_version"] == platform_clv["version"]


def test_a_non_uuid_manifest_organization_id_marks_the_model_unavailable(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    clv_dir = next(p for p in root.iterdir() if p.name.startswith("clv_bgnbd_gg-"))
    manifest = json.loads((clv_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["organization_id"] = "not-a-uuid"
    (clv_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(m for m in load_registry(root).models if m.kind == "clv")

    assert entry.available is False
    assert entry.error_code == CODE_MANIFEST_INVALID


@pytest.mark.parametrize("organization_value", [None, "omitted"])
def test_an_org_orders_manifest_without_an_organization_id_is_unavailable(
    stub_root: Path, tmp_path: Path, organization_value: str | None
) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    clv_dir = next(p for p in root.iterdir() if p.name.startswith("clv_bgnbd_gg-"))
    manifest = json.loads((clv_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["provenance"] = "org_orders"
    if organization_value == "omitted":
        manifest.pop("organization_id", None)
    else:
        manifest["organization_id"] = organization_value
    (clv_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    registry = load_registry(root)
    entry = next(m for m in registry.models if m.kind == "clv")

    assert entry.available is False
    assert entry.error_code == CODE_MANIFEST_INVALID
    assert registry.default("clv") is None


def test_clv_fit_convergence_failure_maps_to_a_422(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    from parley_ml.serving import service as serving_service
    from parley_ml.serving.clv_fit import FitConvergenceError

    root = tmp_path / "models"
    write_stub_uplift(root)
    write_clv_fixture(root)

    def fail(*_args: Any, **_kwargs: Any) -> Any:
        raise FitConvergenceError("did not converge")

    monkeypatch.setattr(serving_service, "fit_org_clv", fail)
    with _client(root) as test_client:
        response = test_client.post("/fit/clv", json=_fit_body(), headers=KEY_HEADER)

    assert response.status_code == 422
    assert response.json()["code"] == "ml.clv_fit.convergence_failed"


# Artifact checks -------------------------------------------------------------------------------------------------


def _copy_stub(stub_root: Path, destination: Path) -> Path:
    shutil.copytree(stub_root, destination)
    return destination


def test_a_bad_checksum_marks_one_model_unavailable_and_the_others_still_score(
    stub_root: Path, tmp_path: Path
) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    uplift_dir = next(p for p in root.iterdir() if p.name.startswith("crm_uplift-"))
    (uplift_dir / UPLIFT_MODEL_FILE).write_bytes(b"tampered")

    with _client(root) as test_client:
        models = test_client.get("/models", headers=KEY_HEADER).json()["models"]
        health = test_client.get("/health").json()
        scored = test_client.post("/score/clv", json=_clv_body([_clv_item()]), headers=KEY_HEADER)
        refused = test_client.post("/score/uplift", json=_uplift_body([_item()]), headers=KEY_HEADER)

    uplift = next(entry for entry in models if entry["kind"] == "uplift")
    assert uplift["status"] == "unavailable"
    assert uplift["error_code"] == CODE_CHECKSUM_MISMATCH
    assert uplift["provenance"] == "stub"
    assert health["models_loaded"] == 1
    assert scored.status_code == 200
    assert refused.status_code == 404
    assert refused.json()["code"] == "ml.score.unknown_model_version"


def test_a_missing_listed_file_is_reported_not_loaded(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    clv_dir = next(p for p in root.iterdir() if p.name.startswith("clv_bgnbd_gg-"))
    (clv_dir / "parameters.json").unlink()

    entry = next(m for m in load_registry(root).models if m.kind == "clv")

    assert entry.available is False
    assert entry.error_code == CODE_FILE_MISSING


def test_an_old_manifest_schema_is_refused(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    clv_dir = next(p for p in root.iterdir() if p.name.startswith("clv_bgnbd_gg-"))
    manifest = json.loads((clv_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["schema_version"] = 1
    (clv_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(m for m in load_registry(root).models if m.kind == "clv")

    assert entry.error_code == CODE_SCHEMA_UNSUPPORTED


def test_a_research_provenance_is_never_served(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    uplift_dir = next(p for p in root.iterdir() if p.name.startswith("crm_uplift-"))
    manifest = json.loads((uplift_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["provenance"] = "criteo_research"
    (uplift_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(m for m in load_registry(root).models if m.kind == "uplift")

    assert entry.error_code == CODE_PROVENANCE_NOT_SERVED


def test_a_listed_path_outside_the_model_directory_is_refused(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    clv_dir = next(p for p in root.iterdir() if p.name.startswith("clv_bgnbd_gg-"))
    manifest = json.loads((clv_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["files"] = {"../parameters.json": "0" * 64}
    (clv_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(m for m in load_registry(root).models if m.kind == "clv")

    assert entry.error_code == CODE_MANIFEST_INVALID


def test_the_service_never_reads_criteo_paths(tmp_path: Path) -> None:
    with pytest.raises(ValueError, match="Criteo"):
        load_registry(tmp_path / "criteo_research" / "models")


# Privacy and failure behavior ------------------------------------------------------------------------------------


def test_logs_carry_counts_and_ids_only(client: TestClient, caplog: pytest.LogCaptureFixture) -> None:
    caplog.set_level(logging.INFO, logger="parley_ml.serving")
    body = _uplift_body([_item(), {"subject_id": "not-a-uuid", "features": {**FEATURES, "value_365d": 7777.25}}])

    client.post("/score/uplift", json=body, headers=KEY_HEADER)
    client.get("/models", headers={"X-Parley-Ml-Key": "wrong-key-value"})

    text = "\n".join(record.getMessage() for record in caplog.records)
    assert "score_uplift" in text
    for forbidden in (SUBJECT, "not-a-uuid", "812.5", "7777.25", "203.1", KEY, "wrong-key-value"):
        assert forbidden not in text


def test_an_unexpected_error_returns_a_generic_500(stub_root: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    def explode(*_args: Any, **_kwargs: Any) -> None:
        raise RuntimeError("feature leak 812.5 for contact")

    monkeypatch.setattr("parley_ml.serving.service.predict_uplift", explode)
    with _client(stub_root) as test_client:
        response = test_client.post("/score/uplift", json=_uplift_body([_item()]), headers=KEY_HEADER)

    assert response.status_code == 500
    assert response.json()["code"] == "ml.internal.unexpected"
    assert response.json()["detail"] == "unexpected error"
    assert "812.5" not in response.text


def test_request_ids_are_echoed_and_used_as_trace_ids(client: TestClient) -> None:
    response = client.get("/models", headers={**KEY_HEADER, "X-Request-Id": "req-abc-123"})
    failed = client.get("/models", headers={"X-Request-Id": "req-abc-456"})

    assert response.headers["X-Request-Id"] == "req-abc-123"
    assert failed.json()["trace_id"] == "req-abc-456"
    ErrorBody.model_validate(failed.json())


def test_a_hostile_request_id_is_replaced(client: TestClient) -> None:
    response = client.get("/health", headers={"X-Request-Id": "bad id with spaces and ' quotes"})

    assert response.headers["X-Request-Id"] != "bad id with spaces and ' quotes"
    assert len(response.headers["X-Request-Id"]) == 36


# Contract files --------------------------------------------------------------------------------------------------


@pytest.mark.parametrize("name", sorted(MODEL_CONTRACTS))
def test_committed_schema_matches_the_pydantic_model(name: str) -> None:
    committed = (CONTRACTS_DIR / f"{name}.schema.json").read_text(encoding="utf-8")

    assert committed == render_schema(name), f"regenerate with scripts/generate_contracts.py ({name})"


def _assert_close(actual: Any, expected: Any, path: str = "$") -> None:
    if isinstance(expected, float):
        assert isinstance(actual, float), path
        assert actual == pytest.approx(expected, rel=1e-9, abs=1e-9), path
    elif isinstance(expected, dict):
        assert isinstance(actual, dict) and set(actual) == set(expected), path
        for key in expected:
            _assert_close(actual[key], expected[key], f"{path}.{key}")
    elif isinstance(expected, list):
        assert isinstance(actual, list) and len(actual) == len(expected), path
        for index, (left, right) in enumerate(zip(actual, expected, strict=True)):
            _assert_close(left, right, f"{path}[{index}]")
    else:
        assert actual == expected, path


def test_committed_samples_match_a_fresh_generation(tmp_path: Path) -> None:
    fresh = generated_files(tmp_path / "scratch")

    for relative, text in fresh.items():
        committed = CONTRACTS_DIR / relative
        assert committed.exists(), f"missing {relative}; run scripts/generate_contracts.py"
        if relative.endswith(".schema.json"):
            assert committed.read_text(encoding="utf-8") == text, relative
        else:
            _assert_close(json.loads(committed.read_text(encoding="utf-8")), json.loads(text), relative)


def test_committed_samples_validate_against_the_contract_models() -> None:
    index = json.loads((SAMPLES_DIR / "index.json").read_text(encoding="utf-8"))
    models = {
        "uplift_response_valid.json": UpliftScoreResponse,
        "uplift_response_partial_rejection.json": UpliftScoreResponse,
        "clv_response_valid.json": ClvScoreResponse,
        "clv_fit_response_valid.json": ClvFitResponse,
        "health_response.json": HealthResponse,
        "models_response.json": ModelsResponse,
        "error_unauthorized.json": ErrorBody,
        "error_batch_too_large.json": ErrorBody,
        "error_schema_mismatch.json": ErrorBody,
        "error_unknown_version.json": ErrorBody,
    }
    for name, model in models.items():
        model.model_validate(json.loads((SAMPLES_DIR / name).read_text(encoding="utf-8")))
    statuses = {sample["name"]: sample["expected_status"] for sample in index["samples"]}
    assert statuses == {
        "uplift_request_valid": 200,
        "uplift_request_partial_rejection": 200,
        "uplift_request_schema_mismatch": 409,
        "uplift_request_unknown_version": 404,
        "uplift_request_batch_too_large": 413,
        "uplift_request_unauthorized": 401,
        "clv_request_valid": 200,
        "clv_fit_request_valid": 200,
    }


def test_the_contract_samples_still_produce_their_recorded_answers(stub_root: Path, tmp_path: Path) -> None:
    index = json.loads((SAMPLES_DIR / "index.json").read_text(encoding="utf-8"))
    root = tmp_path / "models"
    shutil.copytree(stub_root, root)
    with _client(root) as test_client:
        for sample in index["samples"]:
            body = json.loads((SAMPLES_DIR / sample["request"]).read_text(encoding="utf-8"))
            headers = {"X-Request-Id": f"sample-{sample['name'].replace('_', '-')}"}
            if sample["send_key"]:
                headers["X-Parley-Ml-Key"] = KEY
            response = test_client.post(sample["path"], json=body, headers=headers)
            assert response.status_code == sample["expected_status"], sample["name"]


def test_the_stub_refuses_to_sit_beside_a_trained_uplift_artifact(tmp_path: Path) -> None:
    trained = tmp_path / "crm_uplift-20261110-abcdef0"
    trained.mkdir()
    (trained / MANIFEST_FILE).write_text(
        json.dumps({"model_name": "crm_uplift", "version": "crm_uplift-20261110-abcdef0", "provenance": "semi_synthetic"}),
        encoding="utf-8",
    )

    with pytest.raises(ValueError, match="refusing to write the crm_uplift stub"):
        write_stub_into(tmp_path)

    assert sorted(path.name for path in tmp_path.iterdir()) == ["crm_uplift-20261110-abcdef0"]


def test_the_stub_is_written_into_an_empty_folder_and_rewritten_over_itself(tmp_path: Path) -> None:
    first = write_stub_into(tmp_path)
    second = write_stub_into(tmp_path)

    assert first == second
    assert json.loads((first / MANIFEST_FILE).read_text(encoding="utf-8"))["provenance"] == "stub"


def _copy_as_trained(stub_root: Path, destination: Path, trained_at: str) -> str:
    """A valid trained-looking artifact built from the stub boosters: checksums stay right, provenance changes."""
    source = next(path for path in stub_root.iterdir() if path.name.startswith("crm_uplift-"))
    version = "crm_uplift-20260101-abcdef0"
    target = destination / version
    shutil.copytree(source, target)
    manifest = json.loads((target / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["version"] = version
    manifest["provenance"] = "semi_synthetic"
    manifest["trained_at"] = trained_at
    (target / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")
    return version


@pytest.mark.parametrize("trained_at", ["2020-01-01", "2030-01-01"])
@pytest.mark.parametrize("creation_order", ["stub_first", "trained_first"])
def test_the_service_default_prefers_a_trained_model_over_a_stub(
    stub_root: Path, tmp_path: Path, trained_at: str, creation_order: str
) -> None:
    root = tmp_path / "models"
    root.mkdir()
    if creation_order == "stub_first":
        write_stub_uplift(root)
        trained_version = _copy_as_trained(stub_root, root, trained_at)
    else:
        trained_version = _copy_as_trained(stub_root, root, trained_at)
        write_stub_uplift(root)

    registry = load_registry(root)

    assert len(registry.available("uplift")) == 2
    assert registry.default("uplift") is not None
    assert registry.default("uplift").version == trained_version
    assert registry.default("uplift").provenance == "semi_synthetic"


def test_an_uplift_artifact_with_a_reordered_feature_order_is_refused(stub_root: Path, tmp_path: Path) -> None:
    root = tmp_path / "models"
    shutil.copytree(stub_root, root)
    uplift_dir = next(path for path in root.iterdir() if path.name.startswith("crm_uplift-"))
    manifest = json.loads((uplift_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    manifest["feature_order"] = list(reversed(manifest["feature_order"]))
    (uplift_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(model for model in load_registry(root).models if model.kind == "uplift")

    assert entry.available is False
    assert entry.error_code == CODE_FEATURE_ORDER_MISMATCH
    assert load_registry(root).default("uplift") is None


# Learners and defaults -------------------------------------------------------------------------------------------------


def _write_t_learner_artifact(root: Path, stub_root: Path, trained_at: str = "2029-06-01") -> str:
    """A trained-looking T-learner artifact: one booster per arm over the feature order, checksums and schema 2 correct."""
    rng = np.random.default_rng(11)
    matrix = (rng.random((300, len(UPLIFT_FEATURE_ORDER))) * 5).astype(np.float32)
    arm = rng.integers(0, 2, 300)
    outcome = (rng.random(300) < 0.3).astype(np.int8)
    params = {"objective": "binary:logistic", "tree_method": "hist", "device": "cpu", "max_depth": 2, "eta": 0.3, "seed": 11}
    version = f"crm_uplift-{trained_at.replace('-', '')}-1234567"
    directory = root / version
    directory.mkdir(parents=True)
    files: dict[str, str] = {}
    for arm_value, file_name in ((1, UPLIFT_TREATED_FILE), (0, UPLIFT_CONTROL_FILE)):
        rows = arm == arm_value
        booster = xgb.train(params, xgb.DMatrix(matrix[rows], label=outcome[rows]), num_boost_round=5)
        booster.save_model(directory / file_name)
        files[file_name] = sha256_file(directory / file_name)
    stub_dir = next(p for p in stub_root.iterdir() if p.name.startswith("crm_uplift-"))
    base = json.loads((stub_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    base.pop("note", None)
    manifest = {
        **base,
        "version": version,
        "trained_at": trained_at,
        "provenance": "semi_synthetic",
        "learner": UPLIFT_LEARNER_T,
        "files": files,
        "rounds": {"treated": 5, "control": 5},
        "metrics": {"status": "test fixture"},
    }
    (directory / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")
    return version


def _two_learner_root(stub_root: Path, tmp_path: Path) -> tuple[Path, str, str]:
    """Stub S, a trained T (older) and a trained S (newer), plus the CLV fixture: returns root, T version, S version."""
    root = _copy_stub(stub_root, tmp_path / "models")
    t_version = _write_t_learner_artifact(root, stub_root, trained_at="2029-06-01")
    s_version = _copy_as_trained(stub_root, root, "2030-01-01")
    return root, t_version, s_version


def test_a_t_learner_artifact_scores_from_its_two_boosters(stub_root: Path, tmp_path: Path) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    version = _write_t_learner_artifact(root, stub_root)
    entry = next(model for model in load_registry(root).models if model.version == version)
    assert entry.available and entry.learner == UPLIFT_LEARNER_T
    items = [_item(), _item("0192f5a1-0000-7000-8000-000000000002", recency_days=300)]

    with _client(root) as test_client:
        response = test_client.post("/score/uplift", json=_uplift_body(items, version=version), headers=KEY_HEADER)

    assert response.status_code == 200
    treated = xgb.Booster(model_file=str(root / version / UPLIFT_TREATED_FILE))
    control = xgb.Booster(model_file=str(root / version / UPLIFT_CONTROL_FILE))
    matrix = feature_matrix(
        [UpliftFeatures(**FEATURES), UpliftFeatures(**{**FEATURES, "recency_days": 300})]
    )
    expected_treated = treated.inplace_predict(matrix)
    expected_control = control.inplace_predict(matrix)
    for score, p_treated, p_control in zip(response.json()["scores"], expected_treated, expected_control, strict=True):
        assert score["p_treated"] == pytest.approx(float(p_treated), abs=1e-6)
        assert score["p_control"] == pytest.approx(float(p_control), abs=1e-6)


def test_the_default_follows_the_configured_learner_before_the_newest(stub_root: Path, tmp_path: Path) -> None:
    root, t_version, s_version = _two_learner_root(stub_root, tmp_path)

    assert load_registry(root).default("uplift").version == s_version
    assert load_registry(root, {"crm_uplift": UPLIFT_LEARNER_T}).default("uplift").version == t_version
    assert load_registry(root, {"crm_uplift": UPLIFT_LEARNER_S}).default("uplift").version == s_version


def test_models_marks_exactly_one_default_per_kind_with_its_learner(stub_root: Path, tmp_path: Path) -> None:
    root, t_version, _ = _two_learner_root(stub_root, tmp_path)
    settings = ServiceSettings(
        key=KEY,
        artifacts_dir=root,
        config=ServingConfig(max_batch_size=1000, default_learners={"crm_uplift": UPLIFT_LEARNER_T}),
    )

    with TestClient(create_app(settings), raise_server_exceptions=False) as test_client:
        response = test_client.get("/models", headers=KEY_HEADER)

    assert response.status_code == 200
    jsonschema.validate(response.json(), _committed_schema("models_response"))
    models = response.json()["models"]
    uplift_defaults = [m for m in models if m["kind"] == "uplift" and m["is_default"]]
    clv_defaults = [m for m in models if m["kind"] == "clv" and m["is_default"]]
    assert [m["version"] for m in uplift_defaults] == [t_version]
    assert uplift_defaults[0]["learner"] == UPLIFT_LEARNER_T
    assert len(clv_defaults) == 1 and clv_defaults[0]["learner"] is None
    stub = next(m for m in models if m["kind"] == "uplift" and m["provenance"] == "stub")
    assert stub["learner"] == UPLIFT_LEARNER_S and stub["is_default"] is False


@pytest.mark.parametrize("learner_value", ["unknown_learner", None])
def test_an_uplift_manifest_without_a_known_learner_is_refused(stub_root: Path, tmp_path: Path, learner_value: Any) -> None:
    root = _copy_stub(stub_root, tmp_path / "models")
    uplift_dir = next(path for path in root.iterdir() if path.name.startswith("crm_uplift-"))
    manifest = json.loads((uplift_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    if learner_value is None:
        manifest.pop("learner")
    else:
        manifest["learner"] = learner_value
    (uplift_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")

    entry = next(model for model in load_registry(root).models if model.kind == "uplift")

    assert entry.available is False
    assert entry.error_code == CODE_MANIFEST_INVALID
    assert entry.learner is None
    assert load_registry(root).default("uplift") is None


def test_the_serving_config_names_only_known_learners(tmp_path: Path) -> None:
    import yaml

    from parley_ml.serving.settings import SERVING_CONFIG

    production = yaml.safe_load(SERVING_CONFIG.read_text(encoding="utf-8"))
    path = tmp_path / "serving.yaml"
    path.write_text(
        yaml.safe_dump({**production, "max_batch_size": 10, "default_learners": {"crm_uplift": "unknown_learner"}}),
        encoding="utf-8",
    )
    with pytest.raises(ValueError, match="default_learners"):
        load_serving_config(path)

    path.write_text(yaml.safe_dump({**production, "max_batch_size": 10, "default_learners": {}}), encoding="utf-8")
    with pytest.raises(ValueError, match="default_learners"):
        load_serving_config(path)

    path.write_text(
        yaml.safe_dump({**production, "max_batch_size": 10, "default_learners": {"crm_uplift": "t_learner"}}),
        encoding="utf-8",
    )
    assert load_serving_config(path).default_learners == {"crm_uplift": UPLIFT_LEARNER_T}


# Model evaluation ------------------------------------------------------------------------------------------------------


def _with_evaluation(stub_root: Path, destination: Path, **changes: Any) -> tuple[Path, str]:
    """A copy of the stub root whose uplift artifact carries the sample evaluation, listed in the manifest."""
    root = _copy_stub(stub_root, destination)
    uplift_dir = next(path for path in root.iterdir() if path.name.startswith("crm_uplift-"))
    manifest = json.loads((uplift_dir / MANIFEST_FILE).read_text(encoding="utf-8"))
    body = json.loads((SAMPLES_DIR / "model_evaluation.json").read_text(encoding="utf-8"))
    body.update({"model_version": manifest["version"], **changes})
    path = uplift_dir / EVALUATION_FILE
    path.write_text(json.dumps(body), encoding="utf-8")
    manifest["files"][EVALUATION_FILE] = sha256_file(path)
    (uplift_dir / MANIFEST_FILE).write_text(json.dumps(manifest), encoding="utf-8")
    return root, manifest["version"]


def test_the_evaluation_of_a_model_with_the_file_is_served(stub_root: Path, tmp_path: Path) -> None:
    root, version = _with_evaluation(stub_root, tmp_path / "models")

    with _client(root) as test_client:
        response = test_client.get(f"/models/{version}/evaluation", headers=KEY_HEADER)

    assert response.status_code == 200
    body = ModelEvaluation.model_validate(response.json())
    assert body.model_version == version
    assert len(body.deciles) == 10
    assert [metric.key for metric in body.metrics][0] == "share_of_perfect_gain"


def test_a_model_without_the_file_has_no_evaluation_and_an_unknown_version_is_not_found(client: TestClient, stub_root: Path) -> None:
    missing = client.get(f"/models/{_uplift_version(stub_root)}/evaluation", headers=KEY_HEADER)
    unknown = client.get("/models/crm_uplift-20991231-0000000/evaluation", headers=KEY_HEADER)
    anonymous = client.get(f"/models/{_uplift_version(stub_root)}/evaluation")

    assert (missing.status_code, missing.json()["code"]) == (404, "ml.evaluation.not_found")
    assert (unknown.status_code, unknown.json()["code"]) == (404, "ml.score.unknown_model_version")
    assert (anonymous.status_code, anonymous.json()["code"]) == (401, "ml.auth.invalid_key")


def test_an_evaluation_that_breaks_its_checksum_or_the_contract_makes_the_model_unavailable(
    stub_root: Path, tmp_path: Path
) -> None:
    tampered, _ = _with_evaluation(stub_root, tmp_path / "tampered")
    uplift_dir = next(path for path in tampered.iterdir() if path.name.startswith("crm_uplift-"))
    (uplift_dir / EVALUATION_FILE).write_text("{}", encoding="utf-8")
    invalid_root, _ = _with_evaluation(stub_root, tmp_path / "invalid", deciles=[])

    checksum = next(m for m in load_registry(tampered).models if m.kind == "uplift")
    contract = next(m for m in load_registry(invalid_root).models if m.kind == "uplift")

    assert (checksum.available, checksum.error_code) == (False, CODE_CHECKSUM_MISMATCH)
    assert (contract.available, contract.error_code) == (False, CODE_LOAD_FAILED)


def test_the_evaluation_contract_refuses_non_finite_numbers_and_unknown_metrics() -> None:
    body = json.loads((SAMPLES_DIR / "model_evaluation.json").read_text(encoding="utf-8"))
    not_finite = json.loads(json.dumps(body))
    not_finite["metrics"][0]["value"] = float("nan")
    unknown_metric = json.loads(json.dumps(body))
    unknown_metric["metrics"][0]["key"] = "made_up"

    ModelEvaluation.model_validate(body)
    for broken in (not_finite, unknown_metric):
        with pytest.raises(ValueError):
            ModelEvaluation.model_validate(broken)
