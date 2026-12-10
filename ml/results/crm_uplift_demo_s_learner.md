# CRM uplift demo (s_learner): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the treated outcome is simulated from an effect function written in `configs/crm_uplift_demo.yaml`. The numbers show that the pipeline recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by its ranking, not by accuracy.

## Setup

- Artifact: `crm_uplift-20261210-ce9bc41` (provenance `semi_synthetic`, learner `s_learner`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Snapshots: 2010-09-10 → 2010-12-10 → 2011-03-10 → 2011-06-10. Only the last snapshot (the primary one) provides test rows; earlier snapshots add training rows for customers whose primary split is train.
- Customers at the primary snapshot: 4929 eligible (purchase before T0, non-negative value and average). Training rows after stacking: 10231.
- Splits (customer level, stratified by arm and outcome): {'train': 2955, 'validation_model': 495, 'validation_selection': 492, 'test': 987}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds. The two parts never share rows.
- Arms: {'treated': 2486, 'control': 2443} (1 treated, 0 control), shared holdout algorithm, 5000 bps holdout. Observed rates: {'treated_observed_rate': 0.18624296057924378, 'control_observed_rate': 0.17151043798608268}.
- Learner `s_learner`: S-learner, one XGBoost booster over the treatment flag and the 8 features; rounds kept {'s': 50}, early stopping on `validation_model` logloss.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -1, persuadable_uplift_at_least = 0.05, sure_thing_control_rate_at_least = 0.35 (validation macro F1 0.3327; do-not-disturb switched off: no threshold both met the precision floor and improved the macro F1, so the model never emits it).
- True effect of a row: `tau * (1 - P(y0))` for positive tau and `tau * P(y0)` for negative tau, with P(y0) the snapshot's observed baseline purchase rate (0.1647 at the primary snapshot). `tau` alone would overstate the effect, because a positive effect can only convert a non-buyer.

| True segment | Rows | Mean tau | Mean true effect |
|---|---|---|---|
| persuadable | 546 | 0.3000 | 0.2506 |
| sure_thing | 486 | 0.0000 | 0.0000 |
| lost_cause | 602 | 0.0100 | 0.0084 |
| do_not_disturb | 271 | -0.3000 | -0.0494 |
| other | 3024 | 0.0000 | 0.0000 |

## Test split (opened once per run, after the thresholds were frozen; top share 20%)

| Metric | Model point [95 % interval] | Perfect score | Random mean | Random 97.5th pct | Share of perfect |
|---|---|---|---|---|---|
| Mean true effect, top 20% minus all | 0.0914 [0.0782, 0.1065] | 0.1180 | 0.0002 | 0.0100 | 0.77 |
| Share of the perfect gain in the top 20% | 0.7750 (point ratio) | 1.00 | 0.00 | 0.08 | 0.77 |
| AUC persuadable vs rest | 0.9466 [0.9311, 0.9622] | 1.0000 | 0.5001 | 0.5545 | 0.95 |
| Spearman correlation with the true effect | 0.0953 [0.0240, 0.1637] | 1.0000 | 0.0003 | 0.0603 | 0.10 |
| Pearson correlation with the true effect | 0.5728 [0.5247, 0.6189] | 1.0000 | 0.0000 | 0.0583 | 0.57 |
| Qini coefficient | 3.7844 [-1.9164, 9.8514] | 6.1611 | -0.0331 | 7.8168 | 0.61 |
| AUUC | 15.0403 [-12.7531, 40.7569] | 19.6349 | 7.3199 | 23.0188 | 0.77 |
| Uplift in the top 20% (observed outcomes) | 0.1546 [0.0414, 0.2532] | 0.1279 | 0.0177 | 0.1111 | 1.21 |

- The perfect score ranks by the true effect. Random scores are drawn on the same test rows: mean and 97.5th percentile over 300 draws. A model value near the random 97.5th percentile is noise on this test size.
- Intervals are percentile intervals from 200 replicates (Poisson weights for the test-row sampling bootstrap of the ranking metrics, row resampling for AUC and the correlations). They cover test-row sampling only. They do not cover training variance or the outcome draw; the seed table below does.
- The share of the perfect gain is the model's top-20% gain divided by the perfect-score gain. The perfect value of the share row is 1; it is a point ratio and the interval of the raw gain is the row above.

## Seed table (10 outcome/split seeds, the artifact is seed 0)

Each seed redraws the simulated outcomes and the customer split with fixed assignment and booster seeds. No choice uses the test rows; the table only measures how stable the result is.

| Seed | Share of perfect gain | AUC persuadable | Spearman | Pearson | Qini | Qini > 0 |
|---|---|---|---|---|---|---|
| 0 | 0.7750 | 0.9466 | 0.0953 | 0.5728 | 3.7844 | yes |
| 1 | 0.9300 | 0.9749 | 0.0949 | 0.7159 | 3.3289 | yes |
| 2 | 0.8520 | 0.9567 | 0.1757 | 0.6618 | 4.6115 | yes |
| 3 | 0.8681 | 0.9642 | 0.2095 | 0.6328 | 5.8943 | yes |
| 4 | 0.9010 | 0.9908 | 0.3783 | 0.7888 | 7.2456 | yes |
| 5 | 0.8454 | 0.9405 | 0.1806 | 0.5796 | 0.3310 | yes |
| 6 | 0.7547 | 0.9450 | 0.2953 | 0.5991 | 6.9775 | yes |
| 7 | 0.9295 | 0.9880 | 0.2448 | 0.7129 | 3.8146 | yes |
| 8 | 0.9457 | 0.9855 | 0.2448 | 0.7459 | 4.1128 | yes |
| 9 | 0.9162 | 0.9872 | 0.2513 | 0.7574 | 5.6249 | yes |

- Share of perfect gain: mean 0.8718, range [0.7547, 0.9457].
- AUC persuadable vs rest: mean 0.9679, range [0.9405, 0.9908].
- Success criterion, fixed before the run: share of perfect gain at least 0.50 and AUC at least 0.80. Met in every seed.

## Segment labels on test (frozen thresholds)

| Known segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 93 | 0 | 18 | 0 |
| sure_thing | 0 | 77 | 21 | 0 |
| lost_cause | 0 | 0 | 118 | 0 |
| do_not_disturb | 0 | 0 | 46 | 0 |
| other | 110 | 27 | 477 | 0 |

- Macro F1 over the four served labels: 0.4126. Macro F1 over all five known classes, with `other` counted as a class the served rule never emits: 0.3301.
- Do-not-disturb precision on test: no served rows, the label is switched off. A contact is never labeled do_not_disturb on validation unless the threshold reaches the precision floor.
- Mean true effect of the customers served in each segment (test): persuadable 0.1148, sure_thing 0.0000, lost_cause 0.0047, do_not_disturb none.
- `other` is the customers with no injected segment (tau 0). The served model has no such label; those rows are assigned to one of the four segments by the threshold rule.

## Limits

- The effect is injected by construction. A high Qini or correlation shows the pipeline recovers that effect, not that an email changes behaviour.
- No accuracy is claimed anywhere: an individual treatment effect is never observed, so accuracy does not apply.
- Baseline outcomes are one purchase in 30 days from Online Retail II (UK, 2009-2011). Not a marketing exposure log.
- The segment thresholds used the known segments on validation, so the segment scores are optimistic about the served rule. The test split was not used for any choice.
- The demo model is not allowed to drive hard exclusion in the product: its do_not_disturb label is advisory, and excluding a contact is a backend decision reserved for a model with real holdout data.
- Only the demo population: customers with a purchase history. New customers are not covered.

## Reproduce

```bash
uv run --directory ml --group train python -m parley_ml.uplift.train_crm_demo --config configs/crm_uplift_demo.yaml
```

A rerun of this exact config needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_demo_test_access_s_learner.json`. A changed config is refused, so the test split cannot be reused while the procedure is being tuned.
