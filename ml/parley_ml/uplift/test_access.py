"""Test-split access log, shared by the CRM demo pipeline, the crm_uplift benchmarks, tuning and the Criteo final evaluation.

An attempt is appended before the test rows are read. Every attempt records the digest of the uplift and evaluation code
that ran it (``code_sha256``) and, when given, the reason of the attempt (``--reason`` on the benchmark and tuning CLIs).
The demo pipeline also checks the config: a rerun is allowed only with the same config and an explicit ``reproduce``
request; a changed config is refused, so the test split cannot be reused while the procedure is being tuned. The Criteo
final evaluation records its own attempt fields through ``append_attempt``.

A reason recorded after the fact (for example why an attempt was aborted) is written with the ``annotate`` command:

    uv run --directory ml python -m parley_ml.uplift.test_access annotate --log <path> --attempt <n> --reason <text>
"""

from __future__ import annotations

import argparse
import hashlib
import json
from collections.abc import Mapping
from pathlib import Path
from typing import Any, Final

from parley_ml.datasets.checksums import write_json

ACCESS_SCHEMA_VERSION: Final = 1
MODE_FIT: Final = "fit"
MODE_REPRODUCE: Final = "reproduce"
PACKAGE_ROOT: Final = Path(__file__).resolve().parents[1]
CODE_DIRECTORIES: Final[tuple[str, ...]] = ("uplift", "evaluation")
ATTEMPT_FIELD: Final = "attempt"
REASON_FIELD: Final = "reason"
CODE_FIELD: Final = "code_sha256"


class AccessLogError(ValueError):
    """The test split may not be opened by this run."""


def hash_files(*paths: Path) -> str:
    """One digest over several config files, in the order given. The procedure hash of a run that reads several configs."""
    digest = hashlib.sha256()
    for path in paths:
        content = path.read_bytes()
        digest.update(len(content).to_bytes(8, "big"))
        digest.update(content)
    return digest.hexdigest()


def code_sha256(package_root: Path = PACKAGE_ROOT) -> str:
    """One digest over the sources of the uplift and evaluation packages: relative file names and bytes, sorted.

    Line endings are normalized to LF first, so a Windows checkout hashes the same as the repository.
    """
    digest = hashlib.sha256()
    for directory in CODE_DIRECTORIES:
        for path in sorted((package_root / directory).rglob("*.py")):
            name = path.relative_to(package_root).as_posix().encode("utf-8")
            content = path.read_bytes().replace(b"\r\n", b"\n")
            digest.update(len(name).to_bytes(8, "big"))
            digest.update(name)
            digest.update(len(content).to_bytes(8, "big"))
            digest.update(content)
    return digest.hexdigest()


def read_access(path: Path) -> dict[str, Any]:
    if not path.exists():
        return {"schema_version": ACCESS_SCHEMA_VERSION, "attempts": [], "openings": 0}
    data = json.loads(path.read_text(encoding="utf-8"))
    if data.get("schema_version") != ACCESS_SCHEMA_VERSION:
        raise AccessLogError(f"{path}: unsupported access log schema {data.get('schema_version')!r}")
    return data


def check_access(path: Path, config_sha256: str, reproduce: bool) -> None:
    """Refuse a second opening under a changed config, or under the same config without ``reproduce``."""
    if not path.exists():
        return
    data = read_access(path)
    attempts = data.get("attempts", [])
    if not attempts:
        return
    configs = {str(attempt.get("config_sha256")) for attempt in attempts}
    if configs != {config_sha256}:
        raise AccessLogError(
            f"the test split of {path} was opened under a different configuration; "
            "a changed procedure needs a fresh artifact directory, not a reuse of the test split"
        )
    if not reproduce:
        raise AccessLogError(
            f"the test split was already opened under this configuration; rerun with --reproduce for an identical "
            f"reproduction, or use a fresh artifact directory (access log: {path})"
        )


def append_attempt(path: Path, entry: Mapping[str, Any], reason: str | None = None) -> int:
    """Append one attempt before the test rows are read. Returns the attempt number."""
    data = read_access(path)
    number = len(data["attempts"]) + 1
    record: dict[str, Any] = {ATTEMPT_FIELD: number, CODE_FIELD: code_sha256(), **entry}
    if reason:
        record[REASON_FIELD] = reason.strip()
    data["attempts"].append(record)
    _write(path, data)
    return number


def record_attempt(path: Path, config_sha256: str, reproduce: bool, reason: str | None = None) -> int:
    """Append one demo-pipeline or benchmark attempt, tied to its config. Returns the attempt number."""
    return append_attempt(
        path,
        {
            "mode": MODE_REPRODUCE if reproduce else MODE_FIT,
            "config_sha256": config_sha256,
            "opened_test_split": True,
        },
        reason=reason,
    )


def update_attempt(path: Path, number: int, fields: Mapping[str, Any]) -> None:
    data = read_access(path)
    for attempt in data["attempts"]:
        if attempt.get(ATTEMPT_FIELD) == number:
            attempt.update(fields)
    _write(path, data)


def annotate_attempt(path: Path, number: int, reason: str) -> None:
    """Record the reason of an existing attempt. Only its reason field changes."""
    if not reason.strip():
        raise AccessLogError("an attempt reason must not be empty")
    data = read_access(path)
    if not any(attempt.get(ATTEMPT_FIELD) == number for attempt in data["attempts"]):
        raise AccessLogError(f"{path}: there is no attempt {number}")
    update_attempt(path, number, {REASON_FIELD: reason.strip()})


def _write(path: Path, data: dict[str, Any]) -> None:
    data["openings"] = sum(1 for attempt in data["attempts"] if attempt.get("opened_test_split"))
    write_json(path, data)


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description="Maintain a test-split access log.")
    commands = parser.add_subparsers(dest="command", required=True)
    annotate = commands.add_parser("annotate", help="Record the reason of an existing attempt.")
    annotate.add_argument("--log", required=True, type=Path, help="Path to the access log JSON")
    annotate.add_argument("--attempt", required=True, type=int, help="Attempt number in the log")
    annotate.add_argument("--reason", required=True, help="Why the attempt stopped or was aborted")
    args = parser.parse_args(argv)
    if args.command == "annotate":
        annotate_attempt(args.log, args.attempt, args.reason)
        print(f"recorded the reason of attempt {args.attempt} in {args.log}")


if __name__ == "__main__":
    main()
