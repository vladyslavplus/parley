# Learner comparison on the crm_uplift product scenario

> Rows are `validation_selection` of the product scenario of the semi-synthetic generator (real covariates, simulated treated outcomes). The numbers compare the learners on a known simulated effect; they are not an effect estimate.

- Evaluation split: `validation_selection`. Repeats: 10 (repeat 0 is the split of the served model; each repeat re-splits the development customers and draws a new simulated outcome).
- Learners: `t_learner`, `s_learner`, from `model.learners` of the demo config.
- Primary metric: `policy_value_top`. Secondary metrics are reported and do not decide.

## Per-repeat `policy_value_top`

| Repeat | t_learner | s_learner |
|---|---|---|
| 0 | 0.0185 | 0.0197 |
| 1 | 0.0171 | 0.0189 |
| 2 | 0.0183 | 0.0195 |
| 3 | 0.0180 | 0.0191 |
| 4 | 0.0176 | 0.0194 |
| 5 | 0.0182 | 0.0192 |
| 6 | 0.0174 | 0.0189 |
| 7 | 0.0183 | 0.0190 |
| 8 | 0.0170 | 0.0190 |
| 9 | 0.0179 | 0.0193 |

## Summary over repeats

| Metric | t_learner mean | s_learner mean |
|---|---|---|
| policy_value_top | 0.0178 | 0.0192 |
| pehe | 0.0488 | 0.0358 |
| share_of_perfect_gain | 0.8416 | 0.9393 |
| spearman_true_effect | 0.7999 | 0.8793 |
| qini_expected | 0.0134 | 0.0141 |

## Paired differences to the chosen learner (`policy_value_top`)

| Other learner minus `s_learner` | Mean difference | 95% interval | Repeats other >= chosen |
|---|---|---|---|
| t_learner | -0.0014 | [-0.0017, -0.0011] | 0/10 |

## Decision

- Rule: the learner with the highest mean `policy_value_top` over the repeats is chosen (ties go to the learner listed first in the demo config). Every other learner is reported as a paired difference to the chosen one (other minus chosen) with a 95% two-sided t interval.
- Mean `policy_value_top`: t_learner 0.0178, s_learner 0.0192.
- Decision: **s_learner**. Set `default_learners.crm_uplift` in `configs/serving.yaml` to match.

- Rows are `validation_selection` of the product scenario of the semi-synthetic generator (real covariates, simulated treated outcomes). The numbers compare the learners on a known simulated effect; they are not an effect estimate.
