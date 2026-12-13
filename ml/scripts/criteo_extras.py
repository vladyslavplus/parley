"""Extra analyses for the report: EDA, baseline ladder, importance, error slices.

Criteo: train and validation splits only. The test split is not opened (load_bundle refuses it).
Online Retail: calibration period for EDA; the holdout is re-scored with the frozen MAP parameters
for slice analysis only (no fitting, no selection).

Run from ml/ (the paths of the frozen artifacts and of the output directory are relative to ml/ unless given absolute):
    uv run --group train python scripts/criteo_extras.py
    uv run --group train python scripts/criteo_extras.py --output-dir results/criteo_extras --threads 8
"""

from __future__ import annotations

import argparse
import json
import time
from datetime import date
from pathlib import Path
from typing import Any

import numpy as np
import pandas as pd
import xgboost as xgb

from parley_ml.clv import evaluate as ce
from parley_ml.clv.fit import _calibration_summary
from parley_ml.clv.split import daily_purchase_days, holdout_outcomes, split_daily
from parley_ml.evaluation.uplift import qini_coefficient, rank_sample, uplift_at_k
from parley_ml.serving.clv import BetaGeoParameters, GammaGammaParameters, expected_purchases, expected_spend
from parley_ml.uplift.config import load_family_config
from parley_ml.uplift.data import load_bundle

ML_ROOT = Path(__file__).resolve().parents[1]
SEED = 20261112
UPLIFT_CONFIG = "configs/uplift_s.yaml"
CLV_CONFIG = "configs/clv_eval.yaml"
DEFAULT_FINAL_DIR = "artifacts/final"
DEFAULT_CUSTOMERS = "artifacts/online_retail/customers.parquet"
DEFAULT_OUTPUT_DIR = "results/criteo_extras"
DEFAULT_THREADS = 8
OUTPUT_FILE = "extras.json"
NOTE = "Criteo: train/validation only; test split not opened."


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Extra analyses of the Criteo uplift and Online Retail CLV artifacts.")
    parser.add_argument("--output-dir", type=Path, default=Path(DEFAULT_OUTPUT_DIR), help="Where extras.json and arrays go")
    parser.add_argument("--final-dir", type=Path, default=Path(DEFAULT_FINAL_DIR), help="Frozen Criteo artifacts (freeze.json, models)")
    parser.add_argument("--customers", type=Path, default=Path(DEFAULT_CUSTOMERS), help="Online Retail customers parquet")
    parser.add_argument("--threads", type=int, default=DEFAULT_THREADS, help="XGBoost threads")
    args = parser.parse_args(argv)
    args.output_dir = _under_root(args.output_dir)
    args.final_dir = _under_root(args.final_dir)
    args.customers = _under_root(args.customers)
    return args


def _under_root(path: Path) -> Path:
    return path if path.is_absolute() else ML_ROOT / path


def main(argv: list[str] | None = None) -> None:
    args = parse_args(argv)
    out = args.output_dir
    out.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(SEED)
    freeze = json.loads((args.final_dir / "freeze.json").read_text(encoding="utf-8"))
    models = args.final_dir / "models"
    result: dict[str, Any] = {"note": NOTE}
    t0 = time.time()

    def log(msg: str) -> None:
        print(f"[{time.time() - t0:7.1f}s] {msg}", flush=True)

    def booster(outcome: str, family: str, part: str) -> tuple[xgb.Booster, int]:
        b = xgb.Booster()
        b.load_model(str(models / outcome / family / f"seed-{SEED}" / f"{part}.ubj"))
        b.set_param({"device": "cpu", "nthread": args.threads})
        rounds = freeze["validation"][outcome][family][str(SEED)]["rounds"][part]
        return b, int(rounds)

    def pred(b: xgb.Booster, rounds: int, x: np.ndarray, **kw: Any) -> np.ndarray:
        return b.predict(xgb.DMatrix(x), iteration_range=(0, rounds), **kw)

    def s_layout(t: float, x: np.ndarray) -> np.ndarray:
        return np.column_stack([np.full(x.shape[0], t, dtype=np.float32), x]).astype(np.float32, copy=False)

    def scores(outcome: str, family: str, x: np.ndarray) -> np.ndarray:
        if family == "response":
            b, r = booster(outcome, "response", "response")
            return pred(b, r, x)
        if family == "s":
            b, r = booster(outcome, "s", "s")
            return pred(b, r, s_layout(1.0, x)) - pred(b, r, s_layout(0.0, x))
        bt, rt = booster(outcome, "t", "treated")
        bc, rc = booster(outcome, "t", "control")
        return pred(bt, rt, x) - pred(bc, rc, x)

    def metrics(score: np.ndarray, treat: np.ndarray, y: np.ndarray) -> dict[str, Any]:
        s = rank_sample(score, treat, y)
        return {"qini": qini_coefficient(s), "uplift_at_0.10": uplift_at_k(s, 0.10), "uplift_at_0.30": uplift_at_k(s, 0.30)}

    def observed_uplift(treat: np.ndarray, y: np.ndarray) -> dict[str, Any]:
        t, c = y[treat == 1], y[treat == 0]
        pt, pc = t.mean(), c.mean()
        se = np.sqrt(pt * (1 - pt) / len(t) + pc * (1 - pc) / len(c))
        return {"n": int(len(y)), "treated": int(len(t)), "control": int(len(c)), "rate_treated": float(pt),
                "rate_control": float(pc), "uplift": float(pt - pc), "ci": [float(pt - pc - 1.96 * se), float(pt - pc + 1.96 * se)]}

    # ---------------------------------------------------------------- Criteo
    cfg = load_family_config(ML_ROOT / UPLIFT_CONFIG)
    bundle = load_bundle(cfg)
    tr, va = bundle["train"], bundle["validation"]
    feats = list(cfg.features)
    log(f"loaded train {tr.rows} validation {va.rows}")

    # EDA on train
    eda: dict[str, Any] = {"rows": tr.rows, "arms": {}, "features": {}}
    for outcome in ("visit", "conversion"):
        eda["arms"][outcome] = observed_uplift(tr.treatment, tr.outcome(outcome))
    for j, f in enumerate(feats):
        col = tr.features[:, j]
        vals, counts = np.unique(col, return_counts=True)
        eda["features"][f] = {"unique": int(len(vals)), "min": float(col.min()), "max": float(col.max()),
                              "median": float(np.median(col)), "mode_share": float(counts.max() / len(col)),
                              "missing": int(np.isnan(col).sum())}
    # uplift by quintile of each feature (train)
    quint = {}
    for j, f in enumerate(feats):
        col = tr.features[:, j]
        ranks = pd.Series(col).rank(method="average", pct=True).to_numpy()
        q = np.minimum((ranks * 5).astype(int), 4)
        rows: list[dict[str, Any] | None] = []
        for k in range(5):
            m = q == k
            if m.sum() < 1000 or tr.treatment[m].min() == tr.treatment[m].max():
                rows.append(None)
                continue
            rows.append(observed_uplift(tr.treatment[m], tr.outcome("visit")[m]))
        quint[f] = rows
    eda["visit_uplift_by_quintile"] = quint
    result["criteo_eda"] = eda
    log("eda done")

    # Rule without ML: one feature, direction chosen on a train subsample by Qini
    sub = rng.choice(tr.rows, size=1_000_000, replace=False)
    rule_scores = {}
    for j, f in enumerate(feats):
        for sign in (1, -1):
            rule_scores[f"{'+' if sign > 0 else '-'}{f}"] = qini_coefficient(
                rank_sample(sign * tr.features[sub, j].astype(float), tr.treatment[sub], tr.outcome("visit")[sub]))
    best_rule = max(rule_scores, key=rule_scores.get)
    result["rule_selection_train_visit_qini"] = rule_scores
    result["rule"] = best_rule
    log(f"rule {best_rule}")
    sign = 1 if best_rule[0] == "+" else -1
    rule_j = feats.index(best_rule[1:])

    ladder = {}
    for outcome in ("visit", "conversion"):
        y = va.outcome(outcome)
        rows_by_name: dict[str, Any] = {}
        rows_by_name["random"] = metrics(np.random.default_rng(SEED).random(va.rows), va.treatment, y)
        rows_by_name["rule"] = metrics(sign * va.features[:, rule_j].astype(float), va.treatment, y)
        for fam in ("response", "s", "t"):
            sc = scores(outcome, fam, va.features)
            rows_by_name[fam] = metrics(sc, va.treatment, y)
            rows_by_name[fam]["frozen_validation_qini"] = freeze["validation"][outcome][fam][str(SEED)]["qini_coefficient"]
            if outcome == "visit":
                np.save(out / f"val_scores_{fam}.npy", sc.astype(np.float32))
        ladder[outcome] = rows_by_name
        log(f"ladder {outcome}")
    result["ladder_validation"] = ladder

    # Permutation importance for the S-learner, visit, on a validation subsample
    vs = np.sort(np.random.default_rng(SEED + 1).choice(va.rows, size=500_000, replace=False))
    xv, tv, yv = va.features[vs], va.treatment[vs], va.outcome("visit")[vs]
    bs, rs = booster("visit", "s", "s")

    def s_uplift(x: np.ndarray) -> np.ndarray:
        return pred(bs, rs, s_layout(1.0, x)) - pred(bs, rs, s_layout(0.0, x))

    base_q = qini_coefficient(rank_sample(s_uplift(xv), tv, yv))
    perm: dict[str, Any] = {}
    prng = np.random.default_rng(SEED + 2)
    for j, f in enumerate(feats):
        drops = []
        for _ in range(3):
            xp = xv.copy()
            xp[:, j] = xp[prng.permutation(len(xp)), j]
            drops.append(base_q - qini_coefficient(rank_sample(s_uplift(xp), tv, yv)))
        perm[f] = {"mean_drop": float(np.mean(drops)), "std": float(np.std(drops))}
    result["permutation_importance_s_visit"] = {"rows": int(len(vs)), "base_qini": base_q, "features": perm}
    log("permutation done")

    # SHAP-style contributions to the uplift (difference of logit contributions, treated minus control)
    xs = va.features[np.random.default_rng(SEED + 3).choice(va.rows, size=100_000, replace=False)]
    c1 = pred(bs, rs, s_layout(1.0, xs), pred_contribs=True)
    c0 = pred(bs, rs, s_layout(0.0, xs), pred_contribs=True)
    delta = c1 - c0  # columns: treatment, f0..f11, bias
    names = ["treatment", *feats, "bias"]
    result["contrib_uplift_mean_abs"] = {n: float(np.abs(delta[:, i]).mean()) for i, n in enumerate(names)}
    u = s_uplift(xs)
    local = {}
    for label, idx in (("highest", int(np.argmax(u))), ("median", int(np.argsort(u)[len(u) // 2])), ("lowest", int(np.argmin(u)))):
        d = delta[idx, 1:-1]
        top = np.argsort(-np.abs(d))[:3]
        local[label] = {"predicted_uplift": float(u[idx]), "features": {feats[k]: float(xs[idx, k]) for k in top},
                        "contrib": {feats[k]: float(d[k]) for k in top}, "treatment_term": float(delta[idx, 0])}
    result["local_explanations"] = local
    log("contribs done")

    # Error analysis: predicted vs observed uplift by decile of predicted S uplift (full validation)
    s_val = np.load(out / "val_scores_s.npy").astype(float)
    r_val = np.load(out / "val_scores_response.npy").astype(float)
    order = pd.Series(-s_val).rank(method="first").to_numpy()
    dec = np.minimum(((order - 1) / va.rows * 10).astype(int), 9)
    yvis = va.outcome("visit")
    deciles = []
    for k in range(10):
        m = dec == k
        row = observed_uplift(va.treatment[m], yvis[m])
        row["predicted_mean"] = float(s_val[m].mean())
        deciles.append(row)
    result["s_visit_deciles_validation"] = deciles

    # Slices by quartile of the most important feature (permutation)
    key = max(perm, key=lambda f: perm[f]["mean_drop"])
    kj = feats.index(key)
    ranks = pd.Series(va.features[:, kj]).rank(method="average", pct=True).to_numpy()
    qq = np.minimum((ranks * 4).astype(int), 3)
    slices = []
    for k in range(4):
        m = qq == k
        row = {"slice": k, "rows": int(m.sum()), "observed": observed_uplift(va.treatment[m], yvis[m])}
        if m.sum() > 0 and len(np.unique(va.treatment[m])) == 2:
            row["qini_s"] = qini_coefficient(rank_sample(s_val[m], va.treatment[m], yvis[m]))
            row["qini_response"] = qini_coefficient(rank_sample(r_val[m], va.treatment[m], yvis[m]))
            row["uplift10_s"] = uplift_at_k(rank_sample(s_val[m], va.treatment[m], yvis[m]), 0.10)
            row["uplift10_response"] = uplift_at_k(rank_sample(r_val[m], va.treatment[m], yvis[m]), 0.10)
            row["feature_range"] = [float(va.features[m, kj].min()), float(va.features[m, kj].max())]
        slices.append(row)
    result["slices_validation"] = {"feature": key, "quartiles": slices}
    log("slices done")
    del bundle, tr, va

    # ---------------------------------------------------------------- Online Retail II (CLV)
    ec = ce.load_eval_config(ML_ROOT / CLV_CONFIG, root=ML_ROOT)
    fit = json.loads((ec.fit_run_dir / ce.FIT_FILE).read_text(encoding="utf-8"))
    cal_end = date.fromisoformat(fit["counts"]["split"]["calibration_end"])
    hold_end = date.fromisoformat(fit["counts"]["split"]["holdout_end"])
    horizon = (hold_end - cal_end).days
    bg = BetaGeoParameters(**{k: float(fit["bg_nbd"]["parameters"][k]) for k in ("alpha", "r", "a", "b")})
    gg = GammaGammaParameters(**{k: float(fit["gamma_gamma"]["parameters"][k]) for k in ("p", "q", "v")})
    tx = ce._read_transactions(ec.input_dir, fit)
    daily, _ = daily_purchase_days(tx)
    split = split_daily(daily, cal_end, hold_end)
    cal = _calibration_summary(split.calibration, cal_end).set_index("customer_id").sort_index()
    outc = holdout_outcomes(split).set_index("customer_id")
    hrev, _total = ce._holdout_revenue(tx, cal_end, hold_end)
    fr = pd.DataFrame(index=cal.index)
    fr["frequency"], fr["recency"], fr["tenure"], fr["mv"] = cal["frequency"], cal["recency"], cal["T"], cal["monetary_value"]
    fr["actual_days"] = outc["holdout_frequency"].reindex(fr.index).fillna(0).astype(float)
    fr["actual_revenue"] = hrev.reindex(fr.index).fillna(0.0)
    fr["pred_days"] = expected_purchases(bg, fr["frequency"], fr["recency"], fr["tenure"], horizon)
    fr["pred_value"] = fr["pred_days"] * expected_spend(gg, fr["frequency"], fr["mv"])
    cust = pd.read_parquet(args.customers).set_index("customer_id")
    fr["uk"] = cust["country_iso2"].reindex(fr.index).eq("GB")

    # EDA on the calibration period
    cal_lines = tx[tx["invoice_ts"] < pd.Timestamp(cal_end, tz="UTC") + pd.Timedelta(days=1)]
    rev = cal_lines.groupby("customer_id")["line_amount"].sum().sort_values(ascending=False)
    pos = rev.clip(lower=0)
    share_top10 = float(pos.iloc[: int(len(pos) * 0.1)].sum() / pos.sum())
    result["retail_eda"] = {
        "customers": int(len(fr)),
        "frequency_share_zero": float((fr["frequency"] == 0).mean()),
        "frequency_median": float(fr["frequency"].median()),
        "frequency_p90": float(fr["frequency"].quantile(0.9)),
        "calibration_revenue_top10_share": share_top10,
        "uk_share": float(fr["uk"].mean()),
        "cancellation_line_share": float(cal_lines["is_cancellation"].mean()),
        "holdout_buyers_share": float((fr["actual_days"] > 0).mean()),
    }
    np.save(out / "retail_frequency.npy", fr["frequency"].to_numpy())
    np.save(out / "retail_cal_revenue_sorted.npy", pos.to_numpy())

    def capture(score: pd.Series, actual: pd.Series, frac: float = 0.1) -> float:
        o = score.sort_values(ascending=False).index[: max(1, int(len(score) * frac))]
        return float(actual.loc[o].sum() / actual.sum()) if actual.sum() > 0 else float("nan")

    clv_slices = []
    for name, m in (("GB", fr["uk"]), ("other", ~fr["uk"]), ("one_purchase_day", fr["frequency"] == 0),
                    ("repeat", fr["frequency"] > 0)):
        sub_fr = fr[m]
        clv_slices.append({
            "slice": name, "customers": int(len(sub_fr)),
            "spearman": float(sub_fr["pred_value"].corr(sub_fr["actual_revenue"], method="spearman")),
            "top10_capture": capture(sub_fr["pred_value"], sub_fr["actual_revenue"]),
            "days_error_total": float(sub_fr["pred_days"].sum() / sub_fr["actual_days"].sum() - 1),
            "mae_days": float((sub_fr["pred_days"] - sub_fr["actual_days"]).abs().mean()),
        })
    result["clv_slices"] = clv_slices
    fr["abs_err_value"] = (fr["pred_value"] - fr["actual_revenue"]).abs()
    worst = fr.sort_values("abs_err_value", ascending=False).head(5)
    result["clv_worst"] = [
        {"frequency": int(r.frequency), "recency": float(r.recency), "tenure": float(r.tenure), "pred_days": float(r.pred_days),
         "actual_days": float(r.actual_days), "pred_value": float(r.pred_value), "actual_revenue": float(r.actual_revenue),
         "uk": bool(r.uk)} for r in worst.itertuples()]
    result["clv_worst_share_of_abs_error_top1pct"] = float(
        fr["abs_err_value"].sort_values(ascending=False).iloc[: int(len(fr) * 0.01)].sum() / fr["abs_err_value"].sum())
    log("clv done")

    (out / OUTPUT_FILE).write_text(json.dumps(result, indent=1, ensure_ascii=False), encoding="utf-8")
    log("written")


if __name__ == "__main__":
    main()
