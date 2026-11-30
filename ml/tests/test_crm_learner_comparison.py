from parley_ml.uplift.compare_crm_demo import DECISION_S, DECISION_T, paired_comparison

CONFIDENCE = 0.95
THRESHOLD = 0.0


def test_paired_comparison_decides_on_upper_bound() -> None:
    t_values = [0.50, 0.52, 0.48, 0.51, 0.49]
    worse = paired_comparison([v - 0.10 + 0.005 * i for i, v in enumerate(t_values)], t_values, CONFIDENCE, THRESHOLD)
    assert worse["decision"] == DECISION_T
    assert worse["ci_high"] < THRESHOLD
    assert worse["seeds_s_at_least_t"] == 0

    better = paired_comparison([v + 0.02 + 0.005 * i for i, v in enumerate(t_values)], t_values, CONFIDENCE, THRESHOLD)
    assert better["decision"] == DECISION_S
    assert better["ci_low"] < better["mean_difference"] < better["ci_high"]
    assert better["seeds_s_at_least_t"] == 5

    equal = paired_comparison(t_values, t_values, CONFIDENCE, THRESHOLD)
    assert equal["decision"] == DECISION_S
    assert equal["mean_difference"] == 0.0
