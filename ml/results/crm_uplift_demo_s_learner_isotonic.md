# CRM uplift demo (s_learner_isotonic): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated by the generator in `configs/crm_uplift_generator.yaml` (scenario `product`). The numbers show how well the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its ranking.

## Setup

- Artifact: `crm_uplift-20261210-4aad1f7` (provenance `semi_synthetic`, learner `s_learner_isotonic`, scenario `product`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Scenario `mixed_sign__ate0.03__het_high__ctl50__n_all`: family `mixed_sign`, target ATE 0.03, heterogeneity (std of the true effect / ATE) 2, control share 0.5, all customers. Achieved on these rows: ATE 0.0300, std of the true effect 0.0600, true effect from -0.298 to 0.108, 33.4% of rows with a negative effect.
- Panel: 58047 rows of 5630 customers, monthly snapshots 2010-12-01 to 2011-11-01. Outcome: a real purchase within 30 days (baseline rate 0.1843), the treated outcome is simulated and coupled to it.
- Baseline model p0 (generator component, out-of-fold by customer): AUC 0.7988, log loss 0.3776 (prevalence only 0.4778), expected calibration error 0.0037.
- Splits (rows; customers never cross a split): {'train': 34911, 'validation_model': 5762, 'validation_selection': 5851, 'test': 11523}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds; the test customers are fixed once.
- Learner `s_learner_isotonic`: S-learner, one XGBoost booster over the treatment flag and the 8 features; isotonic calibration of each arm probability, fitted on the validation rows of that arm; tuned hyperparameters of the frozen tuned-parameters file; rounds kept {'s': 481}, early stopping on `validation_model` logloss; hyperparameters are those of the benchmark config.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -0.01, persuadable_uplift_at_least = 0.1, sure_thing_control_rate_at_least = 0.6 (validation macro F1 0.5926; do-not-disturb enabled at -0.01, validation precision 0.54 on 1542 rows).

## Test split (opened once per learner after every choice was frozen; top share 20%)

| Metric | Model [95 % interval] | Perfect score | Random mean |
|---|---|---|---|
| Share of the perfect gain in the top 20% | 0.8699 [0.8446, 0.8913] | 1.0000 | 0.0013 |
| Spearman correlation with the true effect | 0.6848 [0.6668, 0.7056] | 1.0000 | 0.0024 |
| Root PEHE (predicted vs true effect, lower is better) | 0.0616 [0.0593, 0.0638] | 0.0000 | 0.0963 |
| ATE bias (mean predicted minus mean true effect) | 0.0035 [0.0017, 0.0056] | 0.0000 | 0.0035 |
| Policy value of the top 20% (true conversions per contact) | 0.0182 [0.0164, 0.0199] | 0.0200 | 0.0059 |
| Qini on expected outcomes (area over random) | 0.0111 [0.0107, 0.0114] | 0.0167 | 0.0000 |
| Qini on observed outcomes (area over random) | 0.0121 [0.0070, 0.0174] | 0.0197 | -0.0001 |
| AUUC on observed outcomes (per contact) | 0.0248 [0.0155, 0.0345] | 0.0312 | 0.0159 |
| DR policy value of the top 20% (observed outcomes) | 0.0179 [0.0102, 0.0261] | 0.0218 | 0.0056 |
| AUC persuadable vs rest | 0.8470 [0.8366, 0.8575] | 1.0000 | 0.5006 |

- Rows: 11523. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of 50 draws). A model value near the random mean is noise.
- Intervals: percentile intervals of 500 customer-level Poisson bootstrap draws (all rows of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome draw; the benchmark report measures those.
- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); the other keys use the known true effect.

## Deciles (1 = highest predicted uplift)

| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |
|---|---|---|---|---|
| 1 | 1153 | +0.2067 | +0.1025 | +0.1404 [+0.0857, +0.1948] |
| 2 | 1152 | +0.1063 | +0.0793 | +0.0236 [-0.0284, +0.0768] |
| 3 | 1152 | +0.0705 | +0.0669 | +0.0397 [-0.0137, +0.0902] |
| 4 | 1153 | +0.0387 | +0.0351 | +0.0318 [-0.0097, +0.0726] |
| 5 | 1152 | +0.0105 | +0.0470 | +0.0657 [+0.0142, +0.1142] |
| 6 | 1152 | +0.0003 | -0.0068 | -0.0206 [-0.0514, +0.0111] |
| 7 | 1153 | -0.0034 | -0.0138 | +0.0003 [-0.0287, +0.0274] |
| 8 | 1152 | -0.0132 | +0.0257 | +0.0156 [-0.0272, +0.0592] |
| 9 | 1152 | -0.0328 | -0.0215 | -0.0107 [-0.0327, +0.0107] |
| 10 | 1152 | -0.0565 | -0.0221 | -0.0111 [-0.0464, +0.0258] |

## Segment labels on test (frozen thresholds)

True labels come from the true effect and baseline (`true_labels` in the generator config).

| True segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 1828 | 78 | 2625 | 738 |
| sure_thing | 14 | 170 | 0 | 0 |
| lost_cause | 2 | 0 | 2272 | 560 |
| do_not_disturb | 3 | 0 | 1221 | 2012 |

- Macro F1 over the four labels: 0.6058.
- Do-not-disturb precision on test: 0.61 on 3310 served rows.
- Mean true effect of the customers served in each segment (test): persuadable 0.0941, sure_thing 0.0423, lost_cause 0.0288, do_not_disturb -0.0072.

## Limits

- The effect is simulated by construction. A high ranking metric shows the model recovers that effect, not that an email changes behaviour.
- No accuracy is claimed: an individual treatment effect is never observed, so accuracy does not apply.
- Baseline outcomes are one purchase in 30 days from Online Retail II (UK, 2009-2011), not a marketing exposure log.
- The segment thresholds used the true labels on validation, so the segment scores are optimistic about the served rule. The test split was not used for any choice.
- The demo model must not drive hard exclusion in the product: its do_not_disturb label is advisory.
- Only the demo population: customers with a purchase history. New customers are not covered.

## Reproduce

```bash
uv run --directory ml --group train python -m parley_ml.uplift.train_crm_demo --config configs/crm_uplift_demo.yaml
```

A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_product_learners_test_access_s_learner_isotonic.json`. Changed configs are refused, so the test split cannot be reused while the procedure is being tuned.
