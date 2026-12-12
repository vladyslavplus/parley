# Learner comparison on the crm_uplift product scenario

> Rows are `validation_selection` of the product scenario of the semi-synthetic generator (real covariates, simulated treated outcomes). The numbers compare the learners on a known simulated effect; they are not an effect estimate.

- Evaluation split: `validation_selection`. Repeats: 10 (repeat 0 is the split of the served model; each repeat re-splits the development customers and draws a new simulated outcome).
- Learners: `s_learner`, `t_learner`, `x_learner`, `dr_learner`, `ensemble`, `s_learner_isotonic`, `t_learner_isotonic`, from `model.learners` of the demo config.
- Primary metric: `policy_value_top`. Secondary metrics are reported and do not decide.

## Per-repeat `policy_value_top`

| Repeat | s_learner | t_learner | x_learner | dr_learner | ensemble | s_learner_isotonic | t_learner_isotonic |
|---|---|---|---|---|---|---|---|
| 0 | 0.0196 | 0.0185 | 0.0186 | 0.0185 | 0.0192 | 0.0189 | 0.0184 |
| 1 | 0.0186 | 0.0173 | 0.0181 | 0.0177 | 0.0181 | 0.0180 | 0.0176 |
| 2 | 0.0193 | 0.0183 | 0.0189 | 0.0185 | 0.0190 | 0.0187 | 0.0180 |
| 3 | 0.0191 | 0.0180 | 0.0187 | 0.0181 | 0.0187 | 0.0191 | 0.0163 |
| 4 | 0.0194 | 0.0182 | 0.0186 | 0.0185 | 0.0189 | 0.0174 | 0.0181 |
| 5 | 0.0189 | 0.0178 | 0.0181 | 0.0178 | 0.0183 | 0.0183 | 0.0178 |
| 6 | 0.0191 | 0.0176 | 0.0180 | 0.0179 | 0.0184 | 0.0184 | 0.0176 |
| 7 | 0.0191 | 0.0183 | 0.0188 | 0.0183 | 0.0188 | 0.0180 | 0.0174 |
| 8 | 0.0189 | 0.0172 | 0.0180 | 0.0183 | 0.0183 | 0.0183 | 0.0181 |
| 9 | 0.0192 | 0.0182 | 0.0189 | 0.0185 | 0.0189 | 0.0183 | 0.0174 |

## Summary over repeats

| Metric | s_learner mean | t_learner mean | x_learner mean | dr_learner mean | ensemble mean | s_learner_isotonic mean | t_learner_isotonic mean |
|---|---|---|---|---|---|---|---|
| policy_value_top | 0.0191 | 0.0180 | 0.0185 | 0.0182 | 0.0187 | 0.0183 | 0.0177 |
| pehe | 0.0346 | 0.0453 | 0.0346 | 0.0365 | 0.0339 | 0.0517 | 0.0607 |
| share_of_perfect_gain | 0.9334 | 0.8500 | 0.8868 | 0.8686 | 0.9003 | 0.8772 | 0.8308 |
| spearman_true_effect | 0.8915 | 0.8241 | 0.8729 | 0.8427 | 0.8806 | 0.7685 | 0.7351 |
| qini_expected | 0.0144 | 0.0138 | 0.0144 | 0.0136 | 0.0144 | 0.0123 | 0.0123 |

## Paired differences to the chosen learner (`policy_value_top`)

| Other learner minus `s_learner` | Mean difference | 95% interval | Repeats other >= chosen |
|---|---|---|---|
| t_learner | -0.0012 | [-0.0013, -0.0010] | 0/10 |
| x_learner | -0.0006 | [-0.0009, -0.0004] | 0/10 |
| dr_learner | -0.0009 | [-0.0010, -0.0008] | 0/10 |
| ensemble | -0.0005 | [-0.0006, -0.0004] | 0/10 |
| s_learner_isotonic | -0.0008 | [-0.0011, -0.0004] | 1/10 |
| t_learner_isotonic | -0.0014 | [-0.0018, -0.0010] | 0/10 |

## Decision

- Rule: the learner with the highest mean `policy_value_top` over the repeats is the best. Learners whose mean is within 0.002 of the best are equally good, and the simplest of them is chosen; the simplicity order is s_learner < t_learner < x_learner < dr_learner < ensemble, an uncalibrated learner before its calibrated version (a tie with no simplicity order goes to the learner listed first in the demo config). Every other learner is reported as a paired difference to the chosen one (other minus chosen) with a 95% two-sided t interval.
- Mean `policy_value_top`: s_learner 0.0191, t_learner 0.0180, x_learner 0.0185, dr_learner 0.0182, ensemble 0.0187, s_learner_isotonic 0.0183, t_learner_isotonic 0.0177.
- Decision: **s_learner**. Written to `default_learners.crm_uplift` in `serving.yaml`.

- Rows are `validation_selection` of the product scenario of the semi-synthetic generator (real covariates, simulated treated outcomes). The numbers compare the learners on a known simulated effect; they are not an effect estimate.
