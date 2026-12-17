# RQ2: CLV ranking, calibration, uncertainty and spend alternatives on a 365-day holdout

Research question RQ2: on a time-based holdout, does BG/NBD + Gamma-Gamma rank future customer value better than the RFM rule and last-period spend, and how well is it calibrated?

Answer for the aligned 365-day split: the result is mixed and mostly negative. On all customers the model ranks worse than the RFM score and last-period spend on Spearman, better than RFM on top-decile capture and Gini, worse than last-period spend on Gini and top-decile capture is tied. On repeat buyers it beats the RFM score on all three ranking measures and ties with last-period spend on all three. On single-order customers it is worse than both baselines. Calibration is poor: the model over-predicts holdout purchase days by 55.6 % for all customers, 45.9 % for repeat buyers and 153.4 % for single-order customers, and the realized holdout revenue lies below the 95 % parameter-uncertainty interval for every population. Spend alternatives that use `first_order_value` improve ranking and cohort revenue error, especially for single-order customers, but make spend-only buyer error worse for repeat buyers and improve only ranking (not buyer MAE) overall.

## Setup

| Item | Value |
|---|---|
| Data | Online Retail II, clean schema v1 (UCI id 502, CC BY 4.0, Chen, Daqing; doi 10.24432/C5CG6D) |
| Calibration | Purchase days from 2009-12-01 up to and including 2010-12-09 (UTC), 374 days, 4,285 customers |
| Holdout | 2010-12-10 to 2011-12-09, exactly 365 days (the served default horizon) |
| Fit | MAP point estimates (PyMC-Marketing 1.3.0, library default priors) plus NUTS posterior draws, run `clv_fit-fe02c8312fca` (`configs/clv_fit.yaml`) |
| Evaluation | Run `clv_eval-47e0602f13c7` (`configs/clv_eval.yaml`), customer bootstrap B = 500, seed 20261109 |
| Population | 4,285 customers with calibration purchases (all), 2,808 with at least one repeat purchase day (repeat buyers), 1,477 with no repeat purchase day (single order) |
| Excluded | 1,567 customers first seen in the holdout. They have no calibration history. Their holdout revenue is 1,477,717.37 GBP, 18.6 % of all holdout revenue (7,963,818.14 GBP); average 943.02 GBP per excluded customer. |
| Target, ranking | Holdout net revenue of all lines (cancellations included) |
| Target, calibration | Holdout purchase days (days with a non-cancellation invoice) |
| Model score | Expected purchase days over the 365-day horizon times expected spend per purchase. Undiscounted, no margin. |
| RFM score | Quintile tiers R, F, M in 1..5, summed (3..15). Recency is days to the last purchase at 2010-12-09. Frequency is distinct purchase invoices and monetary value is net amount, both over the 365 days before 2010-12-09. Tiers come from average percentile ranks, so equal values share a tier. |
| Last-period spend | Net amount of all lines in the 365 days before 2010-12-09 |

The product's `rfm` mode ranks contacts by segment weight, not by this summed R+F+M score. The summed score is used here only as a value-ranking baseline.

Metrics:
- Spearman correlation between score and holdout revenue.
- Top-decile capture: share of holdout revenue held by the top 10 % of customers by score.
- Gini of the cumulative-gains curve (2 x AUC - 1). It depends on the value distribution, so compare within a population only.
- Calibration: relative error of the cohort total purchase days `(sum predicted - sum actual) / sum actual`, and MAE of purchase days per customer.

Tied scores are averaged: customers with the same score share their mean realized revenue. That is the expected curve under random order inside a tie, and the result does not depend on the order of rows.

Intervals are 95 % percentile intervals from 500 customer bootstrap replicates. Differences are paired on the same replicate (model minus baseline). Parameter-uncertainty intervals use the 200 saved NUTS draws evaluated through the closed forms (2.5th and 97.5th percentiles across draws per customer); cohort total intervals use the 2.5th and 97.5th percentiles of the per-draw cohort totals (sum over customers for each draw).

## NUTS posterior and fit diagnostics

Sampling settings: 4 chains, 500 tune and 500 draw iterations per chain (2,000 pooled draws), target acceptance 0.9, seed 20261216, one core job. All 2,000 draws satisfied the closed-form domain constraints for both models, so 200 draws were saved per model by even deterministic thinning (0 draws dropped). Wall time for the whole fit was 114.0 s (budget 900 s).

ArviZ diagnostics across scalar parameters (`alpha, r, a, b, p, q, v`): max R-hat 1.0096 (limit 1.05), min bulk ESS 727.5 (minimum 200).

| Parameter | MAP | Posterior mean | Posterior SD | 95 % interval | R-hat | Bulk ESS |
|---|---:|---:|---:|---|---:|---:|
| BG/NBD alpha | 64.3043 | 64.6174 | 2.1744 | [60.2103, 69.0183] | 1.0020 | 1011.6 |
| BG/NBD r | 0.8140 | 0.8185 | 0.0238 | [0.7716, 0.8615] | 1.0014 | 1034.6 |
| BG/NBD a | 0.00781 | 0.2122 | 2.3447 | [0.00444, 0.2684] | 1.0051 | 1787.4 |
| BG/NBD b | 1.4098 | 63.95 | 690.50 | [1.07399, 102.75] | 1.0068 | 1116.2 |
| BG/NBD phi_dropout (a/(a+b)) | 0.00551 | 0.00460 | 0.00233 | [0.00150, 0.01015] | - | - |
| BG/NBD kappa_dropout (a+b) | 1.4176 | 64.16 | 692.84 | [1.08318, 103.00] | - | - |
| Gamma-Gamma p | 4.5468 | 4.5424 | 0.1505 | [4.2634, 4.8194] | 1.0065 | 851.4 |
| Gamma-Gamma q | 2.0919 | 2.0926 | 0.0612 | [1.9734, 2.2162] | 1.0042 | 893.7 |
| Gamma-Gamma v | 115.2927 | 115.4988 | 4.4368 | [106.6282, 124.0181] | 1.0096 | 727.5 |

The posterior dropout split (`a, b`) is heavy-tailed (`kappa` up to 9,827 in the saved draws, `phi` median 0.00414): the 374-day calibration window does not identify the BG/NBD dropout well. The MAP fit picks a near-zero dropout rate (`phi_dropout` 0.55 % per repeat transaction), and the NUTS posterior agrees on a very low dropout probability. The frequency-monetary correlation on the 2,802 Gamma-Gamma calibration customers is weak: Pearson 0.177, Spearman 0.199. Gamma-Gamma excludes 6 customers with a non-positive mean repeat value; 3 calibration customers have T = 0.

## Ranking and calibration results

### All customers (n = 4,285)

| Metric | Model | RFM score | Last-period spend |
|---|---|---|---|
| Spearman | 0.5567 [0.5339, 0.5813] | 0.6100 [0.5900, 0.6317] | 0.6187 [0.5995, 0.6424] |
| Top-decile capture | 0.6166 [0.5564, 0.6744] | 0.5314 [0.4647, 0.6021] | 0.6143 [0.5540, 0.6760] |
| Gini (cumulative gains) | 0.6960 [0.6483, 0.7402] | 0.6502 [0.6097, 0.6906] | 0.7134 [0.6699, 0.7548] |

Paired differences, model minus baseline:

| Metric | vs RFM score | vs last-period spend |
|---|---|---|
| Spearman | -0.0533 [-0.0681, -0.0385] | -0.0620 [-0.0780, -0.0447] |
| Top-decile capture | +0.0852 [+0.0545, +0.1176] | +0.0023 [-0.0085, +0.0097] |
| Gini | +0.0458 [+0.0324, +0.0570] | -0.0174 [-0.0247, -0.0103] |

Every paired difference on Spearman is negative and its interval is below zero; top-decile capture is better than RFM and tied with last-period spend; Gini is better than RFM and worse than last-period spend.

### Repeat buyers (n = 2,808)

| Metric | Model | RFM score | Last-period spend |
|---|---|---|---|
| Spearman | 0.6197 [0.5928, 0.6463] | 0.5835 [0.5592, 0.6071] | 0.6226 [0.5966, 0.6491] |
| Top-decile capture | 0.5739 [0.5037, 0.6361] | 0.4419 [0.3646, 0.5117] | 0.5810 [0.5137, 0.6433] |
| Gini (cumulative gains) | 0.6676 [0.6145, 0.7140] | 0.5725 [0.5207, 0.6194] | 0.6681 [0.6155, 0.7161] |

Paired differences, model minus baseline:

| Metric | vs RFM score | vs last-period spend |
|---|---|---|
| Spearman | +0.0362 [+0.0160, +0.0548] | -0.0029 [-0.0169, +0.0122] |
| Top-decile capture | +0.1320 [+0.0874, +0.1863] | -0.0070 [-0.0283, +0.0078] |
| Gini | +0.0951 [+0.0792, +0.1135] | -0.0005 [-0.0069, +0.0056] |

Against RFM, the model's advantages on all three ranking measures are positive with intervals above zero. Against last-period spend, all three paired intervals include zero: repeat-buyer ranking is tied with last-period spend.

### Single-order customers (n = 1,477)

| Metric | Model | RFM score | Last-period spend |
|---|---|---|---|
| Spearman | 0.1736 [0.1269, 0.2222] | 0.2284 [0.1802, 0.2793] | 0.2315 [0.1810, 0.2785] |
| Top-decile capture | 0.1299 [0.0823, 0.1723] | 0.2355 [0.1717, 0.2973] | 0.3058 [0.2398, 0.3709] |
| Gini (cumulative gains) | 0.2032 [0.1388, 0.2647] | 0.3225 [0.2606, 0.3803] | 0.3652 [0.2976, 0.4341] |

Paired differences, model minus baseline:

| Metric | vs RFM score | vs last-period spend |
|---|---|---|
| Spearman | -0.0548 [-0.0880, -0.0232] | -0.0579 [-0.1269, +0.0031] |
| Top-decile capture | -0.1056 [-0.1849, -0.0393] | -0.1759 [-0.2532, -0.0976] |
| Gini | -0.1193 [-0.1690, -0.0735] | -0.1620 [-0.2468, -0.0740] |

For single-order customers the model's cold-start score is mostly a function of tenure/population prior and ranks worse than both baselines on all three measures (all deltas negative, intervals mostly below zero).

### Calibration (model only)

| Population | Holdout purchase days sum (actual) | Predicted sum | Cohort total error | MAE per customer (purchase days) |
|---|---:|---:|---|---|
| All customers | 12,190 | 18,966.23 | +55.6 % [+50.4 %, +61.5 %] | 2.54 [2.46, 2.62] |
| Repeat buyers | 11,089 | 16,176.26 | +45.9 % [+40.0 %, +51.3 %] | 3.05 [2.95, 3.15] |
| Single-order | 1,101 | 2,789.97 | +153.4 % [+130.0 %, +177.1 %] | 1.57 [1.51, 1.63] |

By calibration frequency bin (all customers, `results/clv/calibration_by_frequency.csv`):

| Frequency (repeat purchase days) | Customers | Predicted purchase days | Actual purchase days |
|---|---:|---|---|
| 0 | 1,477 | 1.89 [1.84, 1.94] | 0.75 [0.67, 0.82] |
| 1 | 845 | 2.99 [2.89, 3.09] | 1.50 [1.36, 1.67] |
| 2 | 537 | 3.76 [3.60, 3.93] | 1.97 [1.80, 2.14] |
| 3-4 | 603 | 4.94 [4.77, 5.12] | 3.23 [2.91, 3.61] |
| 5-9 | 549 | 7.28 [7.09, 7.50] | 5.09 [4.74, 5.44] |
| 10+ | 274 | 16.99 [15.54, 18.32] | 14.68 [12.88, 16.60] |

The model over-predicts in every bin, worst for frequency 0 and 1. Curves: `results/clv/calibration_by_frequency.png` and `.csv`, `results/clv/cumulative_gains.png` and `.csv`. Full metric table: `results/clv/metrics.csv`.

## Parameter uncertainty intervals

200 NUTS draws, 95 % level, pure closed forms per draw.

| Population | Customers | Median interval width | Median relative width | Cohort CLV [low, high] | Realized holdout revenue | Revenue inside interval? |
|---|---:|---:|---:|---|---:|---|
| All customers | 4,285 | 65.74 | 5.12 % | 9,151,055.42 [8,930,496.07, 9,280,601.20] | 6,486,100.77 | no |
| Repeat buyers | 2,808 | 46.11 | 3.32 % | 7,811,570.00 [7,630,922.06, 7,875,120.35] | 6,115,871.10 | no |
| Single-order | 1,477 | 109.79 | 14.31 % | 1,339,485.42 [1,251,536.41, 1,435,392.09] | 370,229.67 | no |

The parameter intervals are narrow relative to point CLV because most uncertainty is in the weakly identified dropout split; the intervals do not cover realized revenue because the point prediction itself is biased high (+41.1 % cohort revenue error before uncertainty). The uncertainty report is honest: intervals describe parameter uncertainty, not the model's calibration bias.

## Cold-start population prior

For a newly acquired single-order customer (`frequency = 0, recency = 0, tenure = 0, monetary_value = 0`) over the 365-day horizon:

| Expected purchases | Expected spend | Point CLV | 95 % interval |
|---:|---:|---:|---|
| 4.5686 | 480.11 | 2,193.41 | [2,049.47, 2,366.68] |

This prior is reported alongside the 1,567 excluded holdout-only customers. Their average realized holdout revenue is 943.02 GBP over truncated observation windows shorter than 365 days with unknown acquisition timing, so it is not a like-for-like comparison to a full-horizon newly acquired CLV; it shows the excluded cohort's size (18.6 % of holdout revenue) and the uncertainty around acquisition timing. Among included calibration customers, 1,477 are single-order (no repeat purchase day); they receive the same cold-start spend fallback and rank poorly (tables above).

## Gamma-Gamma spend alternatives

Three spend estimators are paired with the same BG/NBD expected purchases on the 365-day holdout:

1. `gamma_gamma`: fitted parametric Gamma-Gamma (population mean spend for frequency 0 or non-positive mean repeat value).
2. `log_linear_spend`: Ridge (`alpha=1.0`) on `log1p(mean_repeat_value)` over the 2,802 calibration Gamma-Gamma customers, features `log1p(frequency)`, `log1p(recency)`, `log1p(tenure)`, `log1p(first_order_value)` (first calibration purchase day net amount; no holdout features), transformed back with Duan smearing `mean(exp(residuals))`.
3. `xgb_spend`: XGBoost regressor (`max_depth=3`, `learning_rate=0.05`, `n_estimators=200`, calibration-only 20 % validation split, early stopping 20 rounds, seed 20261216) on the same log target and features, same Duan smearing.

All models use zero leakage; `first_order_value` is computed from calibration purchase days only. `single_order` customers have `frequency=0`, `recency=0`; Gamma-Gamma gives them one constant population mean, so its spend-only Spearman on single-order buyers is undefined (a tie) and paired deltas for that metric are undefined.

### All customers (n = 4,285)

| Metric | Gamma-Gamma | log-linear (delta vs Gamma) | XGBoost (delta vs Gamma) |
|---|---|---|---|
| CLV Spearman | 0.5567 [0.5339, 0.5813] | 0.6102 [+0.0535, CI +0.0383 to +0.0688] | 0.6141 [+0.0574, CI +0.0440 to +0.0724] |
| CLV top-decile capture | 0.6166 [0.5564, 0.6744] | 0.5981 [-0.0185, CI -0.0368 to -0.0061] | 0.6023 [-0.0143, CI -0.0290 to -0.0021] |
| CLV Gini | 0.6960 [0.6483, 0.7402] | 0.6861 [-0.0099, CI -0.0246 to +0.0015] | 0.6975 [+0.0015, CI -0.0066 to +0.0090] |
| Cohort total revenue relative error | +0.4109 [0.2963, 0.5485] | +0.2148 [-0.1961, CI -0.2791 to -0.1179] | +0.2078 [-0.2031, CI -0.2622 to -0.1511] |
| Holdout-buyer spend MAE | 185.45 [174.53, 198.53] | 212.79 [+27.33, CI +16.00 to +38.46] | 198.44 [+12.99, CI +2.28 to +22.74] |
| Holdout-buyer spend Spearman | 0.5521 [0.5189, 0.5806] | 0.4762 [-0.0759, CI -0.1239 to -0.0325] | 0.5191 [-0.0330, CI -0.0785 to +0.0067] |

### Repeat buyers (n = 2,808)

| Metric | Gamma-Gamma | log-linear (delta vs Gamma) | XGBoost (delta vs Gamma) |
|---|---|---|---|
| CLV Spearman | 0.6197 [0.5928, 0.6463] | 0.5873 [-0.0325, CI -0.0525 to -0.0147] | 0.5936 [-0.0261, CI -0.0433 to -0.0106] |
| CLV top-decile capture | 0.5739 [0.5037, 0.6361] | 0.5601 [-0.0138, CI -0.0348 to +0.0097] | 0.5537 [-0.0203, CI -0.0361 to -0.0039] |
| CLV Gini | 0.6676 [0.6145, 0.7140] | 0.6313 [-0.0362, CI -0.0604 to -0.0188] | 0.6443 [-0.0233, CI -0.0342 to -0.0138] |
| Cohort total revenue relative error | +0.2773 [0.1677, 0.3947] | +0.2309 [-0.0464, CI -0.1512 to +0.0510] | +0.2141 [-0.0632, CI -0.1312 to +0.0088] |
| Holdout-buyer spend MAE | 161.77 [150.39, 176.66] | 208.93 [+47.15, CI +34.59 to +59.74] | 193.76 [+31.98, CI +20.91 to +41.98] |
| Holdout-buyer spend Spearman | 0.7211 [0.6942, 0.7444] | 0.5709 [-0.1503, CI -0.1811 to -0.1191] | 0.5957 [-0.1254, CI -0.1562 to -0.0950] |

### Single-order customers (n = 1,477)

| Metric | Gamma-Gamma | log-linear (delta vs Gamma) | XGBoost (delta vs Gamma) |
|---|---|---|---|
| CLV Spearman | 0.1736 [0.1269, 0.2222] | 0.2430 [+0.0694, CI +0.0472 to +0.0917] | 0.2407 [+0.0671, CI +0.0370 to +0.0959] |
| CLV top-decile capture | 0.1299 [0.0823, 0.1723] | 0.2453 [+0.1154, CI +0.0464 to +0.1934] | 0.2545 [+0.1245, CI +0.0569 to +0.2165] |
| CLV Gini | 0.2032 [0.1388, 0.2647] | 0.3370 [+0.1338, CI +0.0991 to +0.1697] | 0.3505 [+0.1473, CI +0.1009 to +0.1903] |
| Cohort total revenue relative error | +2.6180 [2.2515, 3.1150] | -0.0508 [-2.6688, CI -3.0381 to -2.3921] | +0.1035 [-2.5145, CI -2.8827 to -2.2339] |
| Holdout-buyer spend MAE | 276.52 [251.75, 308.57] | 227.62 [-48.90, CI -68.76 to -28.32] | 216.45 [-60.07, CI -79.53 to -37.84] |
| Holdout-buyer spend Spearman | undefined (constant prior) | 0.4683 (delta undefined) | 0.4176 (delta undefined) |

Full paired comparison incl. share of positive replicates: `results/clv/spend_comparison.csv`.

### Spend alternative findings (honest reading)

- **Single-order improvements are clear**: both alternatives use `first_order_value`, breaking the constant Gamma-Gamma population mean. They raise single-order CLV Spearman by about 0.07, top-decile capture by about 0.12, Gini by about 0.14, reduce cohort total revenue error from +262 % to -5.1 % (log-linear) or +10.4 % (XGBoost), and lower buyer spend MAE from 276.5 to 227.6 or 216.5.
- **All customers**: both alternatives improve CLV Spearman (by +0.053 / +0.057), lower cohort total revenue error from +41.1 % to +21.5 % / +20.8 %, but **worsen** buyer spend MAE (+27.3 / +13.0) and log-linear worsens buyer spend Spearman; both reduce top-decile capture slightly; XGBoost Gini is tied. Neither alternative significantly improves top-decile capture or Gini for all customers.
- **Repeat buyers**: Gamma-Gamma remains better on spend-only buyer MAE and spend Spearman and on CLV ranking (Spearman/Gini/top-decile) than either alternative; the alternatives only slightly reduce cohort total revenue error (interval includes zero for both). So replacing Gamma-Gamma with a spend regression on repeat buyers is not supported for ranking, and its only advantage is aggregate calibration.
- **Verdict**: there is no uniform winner. Keep Gamma-Gamma for repeat-buyer spend ranking; `first_order_value`-based spend models are promising for cold-start/single-order customers but require separate validation before changing the served spend model.

## Negative and partial results (reported as they are)

- **Horizon-aligned calibration is the main negative result**: on the 365-day holdout the BG/NBD + Gamma-Gamma model over-predicts purchase days by +55.6 % overall and +45.9 % for repeat buyers. All calibration frequency bins over-predict. Parameter-uncertainty intervals are narrow (median relative width 5.1 % all customers) and do not contain realized revenue. The fitted dropout probability is tiny (`phi_dropout` MAP 0.55 %, posterior median 0.41 %), while the 374-day calibration window leaves `a`/`b` heavy-tailed; this model is not suitable as a well-calibrated 365-day forecaster on this split without recalibration or a longer calibration history.
- **Ranking is not uniformly better than baselines**: all-customer Spearman is worse than both RFM and last-period spend; single-order ranking is worse than both; repeat buyers beat RFM but tie with last-period spend on every ranking measure (all paired intervals include zero). On all customers, the model beats RFM on top-decile capture and Gini but ties/ loses to last-period spend (top-decile tied, Gini worse).
- **RFM correction**: still using average-rank tiers with tie-averaged cumulative gains; the model's RFM advantage is largest for repeat buyers (+0.1320 [+0.0874, +0.1863] top-decile capture, +0.0951 [+0.0792, +0.1135] Gini, +0.0362 [+0.0160, +0.0548] Spearman) and reverses for single-order customers.
- **Spend alternatives are not universally better**: improvements in CLV ranking and cohort revenue error on all customers coexist with worse buyer spend MAE and slightly worse top-decile capture; on repeat buyers Gamma-Gamma stays better on spend-only metrics.
- **Frequency-monetary correlation**: Pearson 0.177, Spearman 0.199 on 2,802 calibration Gamma-Gamma customers; the independence assumption is weakly violated and reported in `fit.json`.
- **Six customers** with a non-positive mean repeat value (cancellations) receive the population mean spend; three calibration customers have T = 0 and are retained in the fit and counted.

## Limitations

1. One UK non-store online retailer, 2009 to 2011. The results do not transfer to other businesses without refitting.
2. Customers first seen in the holdout are excluded (1,567 customers, 18.6 % of holdout revenue). The model's value for new customers is reported only via the cold-start population prior; their holdout windows are truncated and acquisition timing is unknown.
3. The 374-day calibration window gives a weak BG/NBD dropout estimate (`kappa` posterior heavy tail) and over-predicts the 365-day holdout. No parameter was tuned on the holdout; the over-prediction is a genuine result of this split.
4. Gamma-Gamma assumes independence between frequency and monetary value; the observed correlation is weak-to-moderate (0.18 Pearson / 0.20 Spearman) and reported above.
5. Definitions differ by design. The target and baselines use net revenue of all lines, cancellations included. The model's monetary input is daily net spend on purchase days only, so cancellation-only days are left out; Gamma-Gamma spend and holdout revenue are therefore not the same quantity.
6. The RFM baseline has only 13 distinct score values (3 to 15); ties are handled by averaging realized values within tie groups and average-rank tiers, so the baseline does not depend on row order.
7. Value is undiscounted revenue over 365 days, not profit and not net of contact cost. Priority value `uplift * clv` is a heuristic, not a causal quantity.
8. The frequency-monetary Pearson/Spearman and structural diagnostics are computed on the calibration split only; the holdout was not used to select thresholds, seeds, prior scales or hyperparameters.

## Artifact

`ml/artifacts/models/clv_bgnbd_gg-20261216-fe02c83/` (git-ignored, served from the artifact volume): `parameters.json` holds MAP `bg_nbd`/`gamma_gamma`, `posterior_draws` (method `nuts`, count 200, BG/NBD and Gamma-Gamma arrays) and `population_prior`; `manifest.json` is schema 2 with `organization_id: null`, `horizon_days: 365`, `uncertainty_method: nuts`, training data reference, feature mapping, parameter checksum and the evaluation summary (`population`, `exclusion`, `metrics`, `intervals`, `calibration`, `uncertainty`, `population_prior`). Loader and closed forms: `parley_ml/serving/clv.py`; `ClvScore` exposes `clv_low`, `clv_high` and `is_cold_start`. The closed forms match PyMC-Marketing 1.3.0 on synthetic and calibration checks (`tests/test_clv_closed_form.py`). The pure-SciPy per-organization fitter (`POST /fit/clv`) is parity-tested against PyMC-Marketing MAP on simulated calibration-sized draws (`tests/test_clv_fit_scipy.py`).

## Reproduce

```bash
uv run --directory ml python -m parley_ml.datasets.online_retail --config configs/online_retail.yaml
uv run --directory ml python -m parley_ml.clv.fit --config configs/clv_fit.yaml
uv run --directory ml python -m parley_ml.clv.evaluate --config configs/clv_eval.yaml
uv run --directory ml python scripts/generate_contracts.py
```

Two consecutive evaluation runs produced identical bytes for the CSV, PNG, `evaluation.json`, `manifest.json` and `parameters.json` (checked with the fixed seeds and config).
