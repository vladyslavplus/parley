# CRM uplift demo (x_learner): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated by the generator in `configs/crm_uplift_generator.yaml` (scenario `product`). The numbers show how well the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its ranking.

## Setup

- Artifact: `crm_uplift-20261210-e9d6d13` (provenance `semi_synthetic`, learner `x_learner`, scenario `product`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Scenario `mixed_sign__ate0.03__het_high__ctl50__n_all`: family `mixed_sign`, target ATE 0.03, heterogeneity (std of the true effect / ATE) 2, control share 0.5, all customers. Achieved on these rows: ATE 0.0300, std of the true effect 0.0600, true effect from -0.298 to 0.108, 33.4% of rows with a negative effect.
- Panel: 58047 rows of 5630 customers, monthly snapshots 2010-12-01 to 2011-11-01. Outcome: a real purchase within 30 days (baseline rate 0.1843), the treated outcome is simulated and coupled to it.
- Baseline model p0 (generator component, out-of-fold by customer): AUC 0.7988, log loss 0.3776 (prevalence only 0.4778), expected calibration error 0.0037.
- Splits (rows; customers never cross a split): {'train': 34911, 'validation_model': 5762, 'validation_selection': 5851, 'test': 11523}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds; the test customers are fixed once.
- Learner `x_learner`: X-learner, arm outcome boosters and two imputed-effect boosters over the 8 features; tuned hyperparameters of the frozen tuned-parameters file; rounds kept {'x_mu_treated': 425, 'x_mu_control': 226, 'x_tau_treated': 378, 'x_tau_control': 149}, early stopping on `validation_model` logloss; hyperparameters are those of the benchmark config.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -0.01, persuadable_uplift_at_least = 0.05, sure_thing_control_rate_at_least = 0.6 (validation macro F1 0.6212; do-not-disturb enabled at -0.01, validation precision 0.73 on 1488 rows).

## Test split (opened once per learner after every choice was frozen; top share 20%)

| Metric | Model [95 % interval] | Perfect score | Random mean |
|---|---|---|---|
| Share of the perfect gain in the top 20% | 0.8991 [0.8841, 0.9133] | 1.0000 | 0.0008 |
| Spearman correlation with the true effect | 0.8758 [0.8650, 0.8838] | 1.0000 | 0.0012 |
| Root PEHE (predicted vs true effect, lower is better) | 0.0361 [0.0349, 0.0373] | 0.0000 | 0.0840 |
| ATE bias (mean predicted minus mean true effect) | 0.0041 [0.0030, 0.0054] | 0.0000 | 0.0041 |
| Policy value of the top 20% (true conversions per contact) | 0.0186 [0.0168, 0.0204] | 0.0200 | 0.0059 |
| Qini on expected outcomes (area over random) | 0.0145 [0.0141, 0.0148] | 0.0167 | 0.0000 |
| Qini on observed outcomes (area over random) | 0.0162 [0.0112, 0.0212] | 0.0197 | -0.0001 |
| AUUC on observed outcomes (per contact) | 0.0275 [0.0180, 0.0369] | 0.0312 | 0.0160 |
| DR policy value of the top 20% (observed outcomes) | 0.0171 [0.0093, 0.0256] | 0.0209 | 0.0050 |
| AUC persuadable vs rest | 0.9579 [0.9516, 0.9638] | 1.0000 | 0.5008 |

- Rows: 11523. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of 50 draws). A model value near the random mean is noise.
- Intervals: percentile intervals of 500 customer-level Poisson bootstrap draws (all rows of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome draw; the benchmark report measures those.
- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); the other keys use the known true effect.

## Deciles (1 = highest predicted uplift)

| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |
|---|---|---|---|---|
| 1 | 1153 | +0.1451 | +0.0986 | +0.1055 [+0.0508, +0.1648] |
| 2 | 1152 | +0.1041 | +0.0874 | +0.0836 [+0.0269, +0.1402] |
| 3 | 1152 | +0.0771 | +0.0761 | +0.0327 [-0.0199, +0.0875] |
| 4 | 1153 | +0.0517 | +0.0617 | +0.0662 [+0.0186, +0.1192] |
| 5 | 1152 | +0.0324 | +0.0486 | +0.0322 [-0.0207, +0.0826] |
| 6 | 1152 | +0.0161 | +0.0303 | +0.0033 [-0.0384, +0.0459] |
| 7 | 1153 | -0.0042 | -0.0040 | +0.0029 [-0.0284, +0.0303] |
| 8 | 1152 | -0.0191 | -0.0257 | -0.0134 [-0.0366, +0.0081] |
| 9 | 1152 | -0.0272 | -0.0279 | -0.0251 [-0.0425, -0.0087] |
| 10 | 1152 | -0.0425 | -0.0528 | -0.0379 [-0.0607, -0.0155] |

## Segment labels on test (frozen thresholds)

True labels come from the true effect and baseline (`true_labels` in the generator config).

| True segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 3883 | 74 | 1262 | 50 |
| sure_thing | 89 | 87 | 0 | 8 |
| lost_cause | 92 | 0 | 1860 | 882 |
| do_not_disturb | 38 | 0 | 373 | 2825 |

- Macro F1 over the four labels: 0.6820.
- Do-not-disturb precision on test: 0.75 on 3765 served rows.
- Mean true effect of the customers served in each segment (test): persuadable 0.0839, sure_thing 0.0511, lost_cause 0.0322, do_not_disturb -0.0340.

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

A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_product_learners_test_access_x_learner.json`. Changed configs are refused, so the test split cannot be reused while the procedure is being tuned.
