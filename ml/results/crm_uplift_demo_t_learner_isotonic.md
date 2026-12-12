# CRM uplift demo (t_learner_isotonic): pipeline validation on semi-synthetic data, not an effect estimate

> pipeline validation on semi-synthetic data, not an effect estimate. Covariates and baseline outcomes are real Online Retail II data; the effect of a message is simulated by the generator in `configs/crm_uplift_generator.yaml` (scenario `product`). The numbers show how well the model recovers a known effect. They say nothing about real email effects. No accuracy is reported: the effect of one message on one person is never observed, so an uplift model is judged by known-effect metrics and by its ranking.

## Setup

- Artifact: `crm_uplift-20261210-5f47439` (provenance `semi_synthetic`, learner `t_learner_isotonic`, scenario `product`). It is a candidate for the served `crm_uplift` model; the artifact root is generated and git-ignored.
- Served default: `default_learners` in `configs/serving.yaml` names the learner the API uses when a request omits the version. This report does not choose it. The learner comparison chooses it on validation rows (`results/crm_uplift_learner_comparison.md`).
- Scenario `mixed_sign__ate0.03__het_high__ctl50__n_all`: family `mixed_sign`, target ATE 0.03, heterogeneity (std of the true effect / ATE) 2, control share 0.5, all customers. Achieved on these rows: ATE 0.0300, std of the true effect 0.0600, true effect from -0.298 to 0.108, 33.4% of rows with a negative effect.
- Panel: 58047 rows of 5630 customers, monthly snapshots 2010-12-01 to 2011-11-01. Outcome: a real purchase within 30 days (baseline rate 0.1843), the treated outcome is simulated and coupled to it.
- Baseline model p0 (generator component, out-of-fold by customer): AUC 0.7988, log loss 0.3776 (prevalence only 0.4778), expected calibration error 0.0037.
- Splits (rows; customers never cross a split): {'train': 34911, 'validation_model': 5762, 'validation_selection': 5851, 'test': 11523}. `validation_model` stops the boosters; `validation_selection` chooses the segment thresholds; the test customers are fixed once.
- Learner `t_learner_isotonic`: T-learner, one XGBoost booster per arm over the 8 features; isotonic calibration of each arm probability, fitted on the validation rows of that arm; tuned hyperparameters of the frozen tuned-parameters file; rounds kept {'treated': 425, 'control': 226}, early stopping on `validation_model` logloss; hyperparameters are those of the benchmark config.
- Thresholds chosen on `validation_selection` only: do_not_disturb_uplift_below = -0.01, persuadable_uplift_at_least = 0.02, sure_thing_control_rate_at_least = 0.6 (validation macro F1 0.6304; do-not-disturb enabled at -0.01, validation precision 0.63 on 1684 rows).

## Test split (opened once per learner after every choice was frozen; top share 20%)

| Metric | Model [95 % interval] | Perfect score | Random mean |
|---|---|---|---|
| Share of the perfect gain in the top 20% | 0.8430 [0.8189, 0.8638] | 1.0000 | 0.0022 |
| Spearman correlation with the true effect | 0.7086 [0.6894, 0.7274] | 1.0000 | 0.0035 |
| Root PEHE (predicted vs true effect, lower is better) | 0.0662 [0.0635, 0.0685] | 0.0000 | 0.1042 |
| ATE bias (mean predicted minus mean true effect) | 0.0040 [0.0020, 0.0063] | 0.0000 | 0.0040 |
| Policy value of the top 20% (true conversions per contact) | 0.0178 [0.0162, 0.0194] | 0.0200 | 0.0059 |
| Qini on expected outcomes (area over random) | 0.0118 [0.0113, 0.0122] | 0.0167 | 0.0001 |
| Qini on observed outcomes (area over random) | 0.0149 [0.0099, 0.0209] | 0.0197 | 0.0002 |
| AUUC on observed outcomes (per contact) | 0.0269 [0.0174, 0.0362] | 0.0312 | 0.0162 |
| DR policy value of the top 20% (observed outcomes) | 0.0200 [0.0116, 0.0280] | 0.0220 | 0.0053 |
| AUC persuadable vs rest | 0.8308 [0.8183, 0.8435] | 1.0000 | 0.5014 |

- Rows: 11523. The perfect score ranks by the true effect; a random ranking shuffles the model's own predictions over the rows (mean of 50 draws). A model value near the random mean is noise.
- Intervals: percentile intervals of 500 customer-level Poisson bootstrap draws (all rows of a customer share one weight). They cover test-customer sampling only, not training variation or the outcome draw; the benchmark report measures those.
- `dr_policy_value` and the observed Qini/AUUC use observed outcomes only (valid on any randomized experiment); the other keys use the known true effect.

## Deciles (1 = highest predicted uplift)

| Decile | Rows | Predicted uplift | True uplift | Observed uplift [95 % interval] |
|---|---|---|---|---|
| 1 | 1153 | +0.2321 | +0.1019 | +0.1521 [+0.0936, +0.2091] |
| 2 | 1152 | +0.1210 | +0.0762 | +0.0321 [-0.0207, +0.0866] |
| 3 | 1152 | +0.0557 | +0.0484 | +0.0531 [+0.0058, +0.1046] |
| 4 | 1153 | +0.0390 | +0.0666 | +0.0599 [+0.0092, +0.1168] |
| 5 | 1152 | +0.0167 | +0.0313 | +0.0104 [-0.0317, +0.0511] |
| 6 | 1152 | +0.0032 | +0.0161 | +0.0044 [-0.0430, +0.0502] |
| 7 | 1153 | -0.0090 | +0.0211 | -0.0340 [-0.0770, +0.0044] |
| 8 | 1152 | -0.0246 | -0.0245 | -0.0010 [-0.0219, +0.0233] |
| 9 | 1152 | -0.0346 | -0.0236 | -0.0189 [-0.0460, +0.0077] |
| 10 | 1152 | -0.0669 | -0.0212 | -0.0034 [-0.0492, +0.0414] |

## Segment labels on test (frozen thresholds)

True labels come from the true effect and baseline (`true_labels` in the generator config).

| True segment | persuadable | sure_thing | lost_cause | do_not_disturb |
|---|---|---|---|---|
| persuadable | 3766 | 39 | 920 | 544 |
| sure_thing | 98 | 70 | 0 | 16 |
| lost_cause | 776 | 0 | 1303 | 755 |
| do_not_disturb | 107 | 0 | 459 | 2670 |

- Macro F1 over the four labels: 0.6104.
- Do-not-disturb precision on test: 0.67 on 3985 served rows.
- Mean true effect of the customers served in each segment (test): persuadable 0.0736, sure_thing 0.0409, lost_cause 0.0253, do_not_disturb -0.0213.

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

A rerun of these configs needs `--reproduce` (same inputs, same artifact bytes) and is recorded in the test access log at `artifacts/crm_uplift_product_learners_test_access_t_learner_isotonic.json`. Changed configs are refused, so the test split cannot be reused while the procedure is being tuned.
