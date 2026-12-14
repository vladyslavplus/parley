"""The frozen tuned hyperparameters of the uplift learners: one parameter set per learner component.

The file is written once by ``parley_ml.uplift.tuning`` and read by the benchmark and the product training. Its hash goes
into their procedure hash, so a changed file is a changed procedure.
"""

from __future__ import annotations

from collections.abc import Mapping
from pathlib import Path
from typing import Any, Final

import yaml

from parley_ml.uplift.learners import COMPONENTS, TUNABLE_PARAMS

COMPONENTS_KEY: Final = "components"
HEADER: Final = (
    "# Tuned hyperparameters of the crm_uplift learners, written once by parley_ml.uplift.tuning (do not edit by hand).\n"
    "# One parameter set per learner component; an empty set means the shared settings of the benchmark config.\n"
    "# Rounds are not tuned: early stopping on the validation part sets them.\n"
)


def validated_components(components: Any, names: tuple[str, ...] = COMPONENTS) -> dict[str, dict[str, Any]]:
    """A components mapping that holds exactly ``names``, each with only tunable hyperparameters."""
    if not isinstance(components, Mapping):
        raise ValueError(f"tuned parameters: '{COMPONENTS_KEY}' must be a mapping")
    unknown = sorted(set(components) - set(names))
    missing = sorted(set(names) - set(components))
    if unknown or missing:
        raise ValueError(f"tuned parameters must hold exactly the components {list(names)} (unknown {unknown}, missing {missing})")
    result: dict[str, dict[str, Any]] = {}
    for name in names:
        values = components[name]
        if not isinstance(values, Mapping):
            raise ValueError(f"tuned parameters: component {name} must be a mapping")
        bad = sorted(set(values) - set(TUNABLE_PARAMS))
        if bad:
            raise ValueError(f"tuned parameters: component {name} sets non-tunable keys {bad}")
        result[name] = dict(values)
    return result


def load_tuned_params(path: Path) -> dict[str, dict[str, Any]]:
    """The component -> parameters mapping of a frozen tuned-parameters file."""
    raw = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(raw, Mapping):
        raise ValueError(f"{path} must hold a mapping")
    return validated_components(raw.get(COMPONENTS_KEY))


def tuned_params_text(components: Mapping[str, Mapping[str, Any]], config_sha256: str) -> str:
    """The file body: a header, the procedure hash of the tuning config, and the chosen parameters."""
    body = {"config_sha256": config_sha256, COMPONENTS_KEY: validated_components(components)}
    return HEADER + yaml.safe_dump(body, sort_keys=False)
