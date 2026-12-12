# CRM uplift demo (s_learner): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated by the generator in `configs/crm_uplift_generator.yaml` (scenario `product`). The numbers show how well the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its ranking.

## Setup

- Artifact: `crm_uplift-20261210-0135b6c` (provenance `semi_synthetic`, learner `s_learner`, scenario `product`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Scenario `mixed_sign__ate0.03__het_high__ctl50__n_all`: family `mixed_sign`, target ATE 0.03, heterogeneity (std of the true effect / ATE) 2, control share 0.5, all customers. Achieved on these rows: ATE 0.0300, std of the true effect 0.0600, true effect from -0.298 to 0.108, 33.4% of rows with a negative effect.
- Panel: 58047 rows of 5630 customers, monthly snapshots 2010-12-01 to 2011-11-01. Outcome: a real purchase within 30 days (baseline rate 0.1843), the treated outcome is simulated and coupled to it.
- Baseline model p0 (generator component, out-of-fold by customer): AUC 0.7988, log loss 0.3776 (prevalence only 0.4778), expected calibration error 0.0037.
- Splits (rows; customers never cross a split): {'train': 34911, 'validation_model': 5762, 'validation_selection': 5851, 'test': 11523}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds; the test customers are fixed once.
- Learner `s_learner`: S-learner, one XGBoost booster over the treatment flag and the 8 features; tuned hyperparameters of the frozen tuned-parameters file; rounds kept {'s': 481}, early stopping on `validation_model` logloss; hyperparameters are those of the benchmark config.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -0.01, persuadable_uplift_at_least = 0.02, sure_thing_control_rate_at_least = 0.6 (validation macro F1 0.7730; do-not-disturb enabled at -0.01, validation precision 0.75 on 1181 rows).

## Test split (opened once per learner after every choice was frozen; top share 20%)

| Metric | Model [95 % interval] | Perfect score | Random mean |
|---|---|---|---|
| Share of the perfect gain in the top 20% | 0.9451 [0.9359, 0.9523] | 1.0000 | -0.0006 |
| Spearman correlation with the true effect | 0.8964 [0.8863, 0.9040] | 1.0000 | 0.0006 |
| Root PEHE (predicted vs true effect, lower is better) | 0.0343 [0.0330, 0.0357] | 0.0000 | 0.0764 |
| ATE bias (mean predicted minus mean true effect) | 0.0012 [-0.0001, 0.0025] | 0.0000 | 0.0012 |
| Policy value of the top 20% (true conversions per contact) | 0.0193 [0.0173, 0.0211] | 0.0200 | 0.0058 |
| Qini on expected outcomes (area over random) | 0.0145 [0.0142, 0.0148] | 0.0167 | 0.0000 |
| Qini on observed outcomes (area over random) | 0.0165 [0.0115, 0.0214] | 0.0197 | -0.0002 |
| AUUC on observed outcomes (per contact) | 0.0281 [0.0187, 0.0376] | 0.0312 | 0.0159 |
| DR policy value of the top 20% (observed outcomes) | 0.0171 [0.0092, 0.0256] | 0.0209 | 0.0048 |
| AUC persuadable vs rest | 0.9809 [0.9776, 0.9836] | 1.0000 | 0.5002 |

- Rows: 11523. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of 50 draws). A model value near the random mean is noise.
- Intervals: percentile intervals of 500 customer-level Poisson bootstrap draws (all rows of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome draw; the benchmark report measures those.
- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); the other keys use the known true effect.

## Deciles (1 = highest predicted uplift)

| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |
|---|---|---|---|---|
| 1 | 1153 | +0.1234 | +0.1011 | +0.1233 [+0.0638, +0.1815] |
| 2 | 1152 | +0.0894 | +0.0914 | +0.0548 [+0.0008, +0.1101] |
| 3 | 1152 | +0.0646 | +0.0786 | +0.0887 [+0.0366, +0.1434] |
| 4 | 1153 | +0.0434 | +0.0608 | +0.0410 [-0.0091, +0.0955] |
| 5 | 1152 | +0.0262 | +0.0429 | +0.0174 [-0.0306, +0.0650] |
| 6 | 1152 | +0.0121 | +0.0244 | +0.0237 [-0.0189, +0.0703] |
| 7 | 1153 | -0.0002 | -0.0072 | -0.0117 [-0.0436, +0.0180] |
| 8 | 1152 | -0.0099 | -0.0273 | -0.0103 [-0.0283, +0.0055] |
| 9 | 1152 | -0.0150 | -0.0282 | -0.0413 [-0.0581, -0.0227] |
| 10 | 1152 | -0.0302 | -0.0442 | -0.0301 [-0.0500, -0.0083] |

## Segment labels on test (frozen thresholds)

True labels come from the true effect and baseline (`true_labels` in the generator config).

| True segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 5032 | 11 | 212 | 14 |
| sure_thing | 66 | 118 | 0 | 0 |
| lost_cause | 399 | 0 | 1799 | 636 |
| do_not_disturb | 138 | 0 | 860 | 2238 |

- Macro F1 over the four labels: 0.7596.
- Do-not-disturb precision on test: 0.77 on 2888 served rows.
- Mean true effect of the customers served in each segment (test): persuadable 0.0758, sure_thing 0.0308, lost_cause 0.0017, do_not_disturb -0.0343.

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

A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_product_learners_test_access_s_learner.json`. Changed configs are refused, so the test split cannot be reused while the procedure is being tuned.
