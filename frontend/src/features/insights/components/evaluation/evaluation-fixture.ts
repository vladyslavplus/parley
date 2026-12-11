import type { ModelEvaluation } from "@/features/insights/types";

const SHARES = [0, 0.25, 0.5, 0.75, 1];

// A small evaluation as the API returns it: numbers typed `number | string`,
// one unknown metric key, and intervals on some metrics only.
export function evaluationFixture(
  overrides: Partial<ModelEvaluation> = {},
): ModelEvaluation {
  const points = SHARES.map((share) => ({
    share,
    model: share * 0.08,
    random: share * 0.04,
    perfect: share * 0.1,
  }));
  return {
    modelVersion: "crm_uplift-test",
    learner: "t_learner",
    split: "test",
    rows: "1200",
    dataKind: "semi_synthetic",
    scenario: "product",
    metrics: [
      { key: "share_of_perfect_gain", value: 0.91, ciLow: 0.88, ciHigh: 0.94 },
      { key: "pehe", value: "0.031", ciLow: 0.027, ciHigh: 0.036 },
      { key: "auc_persuadable", value: 0.74, ciLow: null, ciHigh: null },
      { key: "future_metric", value: 1, ciLow: null, ciHigh: null },
    ],
    curves: { qini: { points }, uplift: { points } },
    deciles: [1, 2].map((decile) => ({
      decile,
      rows: 120,
      predictedUplift: 0.12 / decile,
      trueUplift: 0.1 / decile,
      observedUplift: 0.11 / decile,
      ciLow: 0.03,
      ciHigh: 0.19,
    })),
    ...overrides,
  };
}
