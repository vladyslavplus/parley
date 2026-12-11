import { describe, expect, it } from "vitest";

import en from "../../../../messages/en/insights.json";
import uk from "../../../../messages/uk/insights.json";
import { evaluationFixture } from "@/features/insights/components/evaluation/evaluation-fixture";
import {
  EVALUATION_METRIC_KEYS,
  METRIC_FORMATS,
  formatMetricInterval,
  formatMetricValue,
  toEvaluationData,
} from "@/features/insights/lib/evaluation";

describe("evaluation data", () => {
  it("turns the API numbers into numbers and drops metrics it has no name for", () => {
    const data = toEvaluationData(evaluationFixture());

    expect(data.rows).toBe(1200);
    expect(data.metrics.map((metric) => metric.key)).toEqual([
      "share_of_perfect_gain",
      "pehe",
      "auc_persuadable",
    ]);
    expect(data.metrics[1]?.value).toBe(0.031);
    expect(data.metrics[2]?.ciLow).toBeNull();
    expect(data.qini).toHaveLength(5);
  });

  it("formats shares as percent, probabilities as points and the rest plain", () => {
    expect(formatMetricValue("share_of_perfect_gain", 0.91, "en", "p.p.")).toBe(
      "91.0%",
    );
    expect(formatMetricValue("pehe", 0.031, "en", "p.p.")).toBe("3.1 p.p.");
    expect(formatMetricValue("auc_persuadable", 0.742, "en", "p.p.")).toBe(
      "0.742",
    );
    const interval = formatMetricInterval(
      { key: "pehe", value: 0.031, ciLow: 0.027, ciHigh: 0.036 },
      "en",
      "p.p.",
    );
    expect(interval).toBe("2.7 – 3.6 p.p.");
    expect(
      formatMetricInterval(
        { key: "pehe", value: 0.031, ciLow: null, ciHigh: null },
        "en",
        "p.p.",
      ),
    ).toBeNull();
  });

  it("has a name and a hint for every metric key in both locales", () => {
    for (const key of EVALUATION_METRIC_KEYS) {
      expect(METRIC_FORMATS[key]).toBeDefined();
      for (const messages of [en, uk]) {
        const entry = messages.scoring.evaluation.metrics[key];
        expect(entry.label, key).toBeTruthy();
        expect(entry.hint, key).toBeTruthy();
      }
    }
  });
});
