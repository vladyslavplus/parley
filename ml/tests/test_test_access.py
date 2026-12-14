"""Test-split access log: one opening per configuration, a repeat only on request, a changed config refused."""

from __future__ import annotations

from pathlib import Path

import pytest

from parley_ml.uplift.test_access import (
    CODE_DIRECTORIES,
    AccessLogError,
    annotate_attempt,
    check_access,
    code_sha256,
    read_access,
    record_attempt,
)

CONFIG = "a" * 64
OTHER = "b" * 64


def test_a_first_opening_is_allowed_and_recorded(tmp_path: Path) -> None:
    path = tmp_path / "test_access.json"

    check_access(path, CONFIG, reproduce=False)
    attempt = record_attempt(path, CONFIG, reproduce=False)

    data = read_access(path)
    assert attempt == 1
    assert data["openings"] == 1
    assert data["attempts"][0]["config_sha256"] == CONFIG
    assert data["attempts"][0]["mode"] == "fit"


def test_a_second_opening_of_the_same_config_needs_reproduce(tmp_path: Path) -> None:
    path = tmp_path / "test_access.json"
    record_attempt(path, CONFIG, reproduce=False)

    with pytest.raises(AccessLogError, match="--reproduce"):
        check_access(path, CONFIG, reproduce=False)

    check_access(path, CONFIG, reproduce=True)
    record_attempt(path, CONFIG, reproduce=True)
    assert read_access(path)["openings"] == 2


def test_a_changed_config_cannot_reuse_the_test_split(tmp_path: Path) -> None:
    path = tmp_path / "test_access.json"
    record_attempt(path, CONFIG, reproduce=False)

    with pytest.raises(AccessLogError, match="different configuration"):
        check_access(path, OTHER, reproduce=True)


def test_an_attempt_records_the_code_it_ran_and_its_reason_can_be_annotated_later(tmp_path: Path) -> None:
    path = tmp_path / "test_access.json"
    record_attempt(path, CONFIG, reproduce=False)

    annotate_attempt(path, 1, "  aborted at 3/80 cells  ")
    data = read_access(path)

    assert data["attempts"][0]["reason"] == "aborted at 3/80 cells"
    assert data["attempts"][0]["code_sha256"] == code_sha256()
    with pytest.raises(AccessLogError, match="no attempt 2"):
        annotate_attempt(path, 2, "unknown")


def test_code_hash_ignores_the_line_endings_of_the_checkout(tmp_path: Path) -> None:
    source = "def value() -> int:\n    return 1\n"
    for checkout, newline in (("lf", "\n"), ("crlf", "\r\n")):
        for directory in CODE_DIRECTORIES:
            (tmp_path / checkout / directory).mkdir(parents=True)
            (tmp_path / checkout / directory / "module.py").write_bytes(source.replace("\n", newline).encode("utf-8"))
    assert code_sha256(tmp_path / "lf") == code_sha256(tmp_path / "crlf")
