# S-learner against T-learner on the crm_uplift fixture

> Rows are `validation_selection` of a semi-synthetic fixture (real covariates, simulated treated outcomes). The numbers compare two learners on a known injected effect; they are not an effect estimate.

- Evaluation split: `validation_selection`. Seeds: 10 (seed 0 is the primary fixture).
- Primary metric: `share_of_perfect_gain`. Secondary metrics are reported and do not decide.

## Per-seed `share_of_perfect_gain`

| Seed | S-learner | T-learner | S minus T |
|---|---|---|---|
| 0 | 0.8054 | 0.9650 | -0.1596 |
| 1 | 0.9254 | 0.8887 | +0.0367 |
| 2 | 0.7872 | 0.8195 | -0.0323 |
| 3 | 0.7875 | 0.9515 | -0.1640 |
| 4 | 0.9156 | 0.9614 | -0.0458 |
| 5 | 0.9446 | 0.9229 | +0.0216 |
| 6 | 0.7352 | 0.9355 | -0.2002 |
| 7 | 0.9297 | 0.9122 | +0.0176 |
| 8 | 0.8958 | 0.8971 | -0.0013 |
| 9 | 0.9224 | 0.8286 | +0.0938 |

## Summary over seeds

| Metric | S mean | T mean | Mean S minus T | 95% interval | Seeds S >= T |
|---|---|---|---|---|---|
| share_of_perfect_gain | 0.8649 | 0.9082 | -0.0433 | [-0.1140, +0.0273] | 4/10 |
| auc_persuadable | 0.9677 | 0.9700 | -0.0023 | [-0.0217, +0.0171] | 5/10 |
| spearman_effect | 0.2437 | 0.4301 | -0.1864 | [-0.2627, -0.1101] | 0/10 |
| qini_coefficient | 3.0858 | 3.1866 | -0.1008 | [-1.5139, +1.3122] | 6/10 |

## Decision

- Rule: S-learner is chosen when the upper bound of the 95% two-sided t interval of the mean paired difference (S minus T) of `share_of_perfect_gain` is at least 0; otherwise the T-learner is kept.
- Upper bound of the primary interval: +0.0273.
- Decision: **s_learner**.

- Rows are `validation_selection` of a semi-synthetic fixture (real covariates, simulated treated outcomes). The numbers compare two learners on a known injected effect; they are not an effect estimate.
