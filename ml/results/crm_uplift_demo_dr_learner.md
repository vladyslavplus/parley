# CRM uplift demo (dr_learner): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated by the generator in `configs/crm_uplift_generator.yaml` (scenario `product`). The numbers show how well the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its ranking.

## Setup

- Artifact: `crm_uplift-20261210-e68815d` (provenance `semi_synthetic`, learner `dr_learner`, scenario `product`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Scenario `mixed_sign__ate0.03__het_high__ctl50__n_all`: family `mixed_sign`, target ATE 0.03, heterogeneity (std of the true effect / ATE) 2, control share 0.5, all customers. Achieved on these rows: ATE 0.0300, std of the true effect 0.0600, true effect from -0.298 to 0.108, 33.4% of rows with a negative effect.
- Panel: 58047 rows of 5630 customers, monthly snapshots 2010-12-01 to 2011-11-01. Outcome: a real purchase within 30 days (baseline rate 0.1843), the treated outcome is simulated and coupled to it.
- Baseline model p0 (generator component, out-of-fold by customer): AUC 0.7988, log loss 0.3776 (prevalence only 0.4778), expected calibration error 0.0037.
- Splits (rows; customers never cross a split): {'train': 34911, 'validation_model': 5762, 'validation_selection': 5851, 'test': 11523}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds; the test customers are fixed once.
- Learner `dr_learner`: DR-learner, arm outcome boosters cross-fitted by customer and a booster on the doubly robust pseudo-outcome; tuned hyperparameters of the frozen tuned-parameters file; rounds kept {'dr_mu_treated': 425, 'dr_mu_control': 226, 'dr_effect': 255}, early stopping on `validation_model` logloss; hyperparameters are those of the benchmark config.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -0.01, persuadable_uplift_at_least = 0.05, sure_thing_control_rate_at_least = 0.6 (validation macro F1 0.6033; do-not-disturb enabled at -0.01, validation precision 0.69 on 1264 rows).

## Test split (opened once per learner after every choice was frozen; top share 20%)

| Metric | Model [95 % interval] | Perfect score | Random mean |
|---|---|---|---|
| Share of the perfect gain in the top 20% | 0.8677 [0.8467, 0.8874] | 1.0000 | -0.0012 |
| Spearman correlation with the true effect | 0.8482 [0.8359, 0.8578] | 1.0000 | 0.0005 |
| Root PEHE (predicted vs true effect, lower is better) | 0.0356 [0.0342, 0.0372] | 0.0000 | 0.0789 |
| ATE bias (mean predicted minus mean true effect) | 0.0030 [0.0019, 0.0043] | 0.0000 | 0.0030 |
| Policy value of the top 20% (true conversions per contact) | 0.0182 [0.0164, 0.0201] | 0.0200 | 0.0058 |
| Qini on expected outcomes (area over random) | 0.0139 [0.0135, 0.0142] | 0.0167 | 0.0000 |
| Qini on observed outcomes (area over random) | 0.0150 [0.0098, 0.0195] | 0.0197 | -0.0001 |
| AUUC on observed outcomes (per contact) | 0.0277 [0.0183, 0.0370] | 0.0312 | 0.0159 |
| DR policy value of the top 20% (observed outcomes) | 0.0217 [0.0138, 0.0298] | 0.0209 | 0.0046 |
| AUC persuadable vs rest | 0.9565 [0.9496, 0.9627] | 1.0000 | 0.5002 |

- Rows: 11523. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of 50 draws). A model value near the random mean is noise.
- Intervals: percentile intervals of 500 customer-level Poisson bootstrap draws (all rows of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome draw; the benchmark report measures those.
- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); the other keys use the known true effect.

## Deciles (1 = highest predicted uplift)

| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |
|---|---|---|---|---|
| 1 | 1153 | +0.1190 | +0.0953 | +0.0816 [+0.0222, +0.1414] |
| 2 | 1152 | +0.0963 | +0.0862 | +0.1323 [+0.0780, +0.1940] |
| 3 | 1152 | +0.0758 | +0.0781 | +0.0187 [-0.0381, +0.0783] |
| 4 | 1153 | +0.0543 | +0.0614 | +0.0630 [+0.0186, +0.1123] |
| 5 | 1152 | +0.0357 | +0.0463 | +0.0099 [-0.0309, +0.0556] |
| 6 | 1152 | +0.0199 | +0.0295 | +0.0326 [-0.0136, +0.0762] |
| 7 | 1153 | -0.0000 | -0.0073 | -0.0041 [-0.0342, +0.0233] |
| 8 | 1152 | -0.0134 | -0.0248 | -0.0139 [-0.0386, +0.0085] |
| 9 | 1152 | -0.0258 | -0.0327 | -0.0271 [-0.0450, -0.0077] |
| 10 | 1152 | -0.0395 | -0.0398 | -0.0311 [-0.0522, -0.0133] |

## Segment labels on test (frozen thresholds)

True labels come from the true effect and baseline (`true_labels` in the generator config).

| True segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 4033 | 55 | 1158 | 23 |
| sure_thing | 94 | 79 | 0 | 11 |
| lost_cause | 177 | 0 | 1840 | 817 |
| do_not_disturb | 72 | 0 | 850 | 2314 |

- Macro F1 over the four labels: 0.6517.
- Do-not-disturb precision on test: 0.73 on 3165 served rows.
- Mean true effect of the customers served in each segment (test): persuadable 0.0814, sure_thing 0.0469, lost_cause 0.0205, do_not_disturb -0.0330.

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

A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_product_learners_test_access_dr_learner.json`. Changed configs are refused, so the test split cannot be reused while the procedure is being tuned.
