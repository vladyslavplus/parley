"""Monthly snapshot panel of the ``crm_uplift`` generator: real features and real baseline outcomes.

Rows are (customer, snapshot). Features are the eight feature-schema-1 fields computed as of T0 from demo orders before
T0 (``parley_ml.features.crm``). The baseline outcome ``y0`` is real: a purchase in (T0, T0 + outcome window]. Nothing
synthetic happens here; the effect is added in ``crm_generator``.
"""

from __future__ import annotations

import hashlib
import uuid
from dataclasses import dataclass
from pathlib import Path
from typing import Final

import pandas as pd

from parley_ml.features.crm import FEATURE_FIELDS, eligible_contacts, feature_frame
from parley_ml.features.customer_metrics import ORDER_COLUMNS

CONTACT_KIND: Final = "contact"  # the kind string the backend demo seed hashes into contact ids
CUSTOMER_COLUMN: Final = "customer_ref"
CONTACT_COLUMN: Final = "contact_id"
SNAPSHOT_COLUMN: Final = "t0"
BASELINE_OUTCOME_COLUMN: Final = "y0"
PANEL_KEY_COLUMNS: Final[tuple[str, ...]] = (CUSTOMER_COLUMN, SNAPSHOT_COLUMN)


@dataclass(frozen=True)
class PanelSettings:
    min_history_days: int
    outcome_window_days: int
    step_months: int


def demo_contact_id(customer_ref: str) -> str:
    """Contact id the backend demo seed derives: MD5 of ``contact:<customer ref>`` rendered as a UUID.

    Mirrors ``DemoIdentifiers.Derive`` in the Crm module, so the id here is the id the service receives.
    """
    digest = hashlib.md5(f"{CONTACT_KIND}:{customer_ref}".encode("utf-8")).hexdigest()
    return str(uuid.UUID(hex=digest))


def load_demo_orders(export_dir: Path) -> pd.DataFrame:
    """Cleaned orders in the ``ORDER_COLUMNS`` layout; ``contact_id`` holds the customer reference (text)."""
    raw = pd.read_csv(export_dir / "orders.csv.gz", dtype={"invoice_no": str, "customer_id": str})
    orders = pd.DataFrame(
        {
            "order_id": raw["invoice_no"],
            "contact_id": raw["customer_id"],
            "ordered_at": pd.to_datetime(raw["ordered_at"], utc=True),
            "total_amount": raw["total_amount"].astype(float),
            "is_cancellation": raw["is_cancellation"].astype(int) == 1,
        }
    )
    return orders[list(ORDER_COLUMNS)]


def load_customer_refs(export_dir: Path) -> list[str]:
    return pd.read_csv(export_dir / "contacts.csv.gz", dtype={"customer_id": str})["customer_id"].tolist()


def snapshot_instants(orders: pd.DataFrame, settings: PanelSettings) -> list[pd.Timestamp]:
    """Month-start T0 values (UTC, 00:00) from the first with enough history to the last with a complete outcome window.

    The first T0 is the first month start on or after ``first order date + min_history_days``. The last T0 is the last
    one with ``T0 + outcome window <= last order``. ``step_months`` spaces the snapshots.
    """
    first_day = orders["ordered_at"].min().normalize()
    last_order = orders["ordered_at"].max()
    earliest = first_day + pd.Timedelta(days=settings.min_history_days)
    t0 = earliest if earliest == earliest.replace(day=1) else (earliest.replace(day=1) + pd.DateOffset(months=1))
    window = pd.Timedelta(days=settings.outcome_window_days)
    instants: list[pd.Timestamp] = []
    while t0 + window <= last_order:
        instants.append(t0)
        t0 = t0 + pd.DateOffset(months=settings.step_months)
    if not instants:
        raise ValueError("the data allow no snapshot with the configured history and outcome window")
    return instants


def snapshot_rows(orders: pd.DataFrame, customer_refs: list[str], t0: pd.Timestamp, outcome_window_days: int) -> pd.DataFrame:
    """One row per eligible customer at ``t0``: the eight features and the real baseline outcome ``y0``."""
    as_of = t0 - pd.Timedelta(seconds=1)  # last instant whose orders count as history
    features = eligible_contacts(feature_frame(orders, customer_refs, [], as_of))
    purchases = orders.loc[~orders["is_cancellation"]]
    window = purchases.loc[
        (purchases["ordered_at"] > t0) & (purchases["ordered_at"] <= t0 + pd.Timedelta(days=outcome_window_days))
    ]
    bought = set(window["contact_id"])
    frame = features.reset_index().rename(columns={"contact_id": CUSTOMER_COLUMN})
    frame[CUSTOMER_COLUMN] = frame[CUSTOMER_COLUMN].astype(str)
    frame.insert(1, CONTACT_COLUMN, [demo_contact_id(ref) for ref in frame[CUSTOMER_COLUMN]])
    frame.insert(2, SNAPSHOT_COLUMN, t0)
    frame[BASELINE_OUTCOME_COLUMN] = frame[CUSTOMER_COLUMN].isin(bought).astype(int)
    return frame


def build_panel(orders: pd.DataFrame, customer_refs: list[str], settings: PanelSettings) -> pd.DataFrame:
    """The monthly panel, sorted by (customer, snapshot), index reset. Columns: customer_ref, contact_id, t0, FEATURE_FIELDS, y0."""
    parts = [
        snapshot_rows(orders, customer_refs, t0, settings.outcome_window_days)
        for t0 in snapshot_instants(orders, settings)
    ]
    panel = pd.concat(parts, ignore_index=True)
    panel = panel.sort_values(list(PANEL_KEY_COLUMNS), kind="mergesort").reset_index(drop=True)
    return panel[[CUSTOMER_COLUMN, CONTACT_COLUMN, SNAPSHOT_COLUMN, *FEATURE_FIELDS, BASELINE_OUTCOME_COLUMN]]
