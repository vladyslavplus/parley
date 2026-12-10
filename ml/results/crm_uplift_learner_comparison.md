# Learner comparison on the crm_uplift fixture

> Rows are `validation_selection` of a semi-synthetic fixture (real covariates, simulated treated outcomes). The numbers compare the learners on a known injected effect; they are not an effect estimate.

- Evaluation split: `validation_selection`. Seeds: 10 (seed 0 is the primary fixture).
- Learners: `t_learner`, `s_learner`, from `model.learners` of the demo config.
- Primary metric: `share_of_perfect_gain`. Secondary metrics are reported and do not decide.

## Per-seed `share_of_perfect_gain`

| Seed | t_learner | s_learner |
|---|---|---|
| 0 | 0.9650 | 0.8054 |
| 1 | 0.8887 | 0.9254 |
| 2 | 0.8195 | 0.7872 |
| 3 | 0.9515 | 0.7875 |
| 4 | 0.9614 | 0.9156 |
| 5 | 0.9229 | 0.9446 |
| 6 | 0.9355 | 0.7352 |
| 7 | 0.9122 | 0.9297 |
| 8 | 0.8971 | 0.8958 |
| 9 | 0.8286 | 0.9224 |

## Summary over seeds

| Metric | t_learner mean | s_learner mean |
|---|---|---|
| share_of_perfect_gain | 0.9082 | 0.8649 |
| auc_persuadable | 0.9700 | 0.9677 |
| spearman_effect | 0.4301 | 0.2437 |
| qini_coefficient | 3.1866 | 3.0858 |

## Paired differences to the chosen learner (`share_of_perfect_gain`)

| Other learner minus `t_learner` | Mean difference | 95% interval | Seeds other >= chosen |
|---|---|---|---|
| s_learner | -0.0433 | [-0.1140, +0.0273] | 4/10 |

## Decision

- Rule: the learner with the highest mean `share_of_perfect_gain` over the seed table is chosen (ties go to the learner listed first in the demo config). Every other learner is reported as a paired difference to the chosen one (other minus chosen) with a 95% two-sided t interval.
- Mean `share_of_perfect_gain`: t_learner 0.9082, s_learner 0.8649.
- Decision: **t_learner**. Set `default_learners.crm_uplift` in `configs/serving.yaml` to match.

- Rows are `validation_selection` of a semi-synthetic fixture (real covariates, simulated treated outcomes). The numbers compare the learners on a known injected effect; they are not an effect estimate.
