import { toNumber } from "@/features/campaigns/types";
import type { ModelEvaluation } from "@/features/insights/types";
import { formatNumber } from "@/lib/formatters";

// The closed set of evaluation metrics, in the order the contract lists them.
// Names and hints live in `insights.scoring.evaluation.metrics.<key>`.
export const EVALUATION_METRIC_KEYS = [
  "share_of_perfect_gain",
  "spearman_true_effect",
  "pehe",
  "ate_bias",
  "policy_value_top",
  "qini_expected",
  "qini_observed",
  "auuc_observed",
  "dr_policy_value",
  "auc_persuadable",
] as const;

export type EvaluationMetricKey = (typeof EVALUATION_METRIC_KEYS)[number];

// How a metric reads best: a share as a percent, a difference of probabilities
// as percent points, anything else (correlations, areas) as a plain number.
export type MetricFormat = "percent" | "points" | "plain";

export const METRIC_FORMATS: Record<EvaluationMetricKey, MetricFormat> = {
  share_of_perfect_gain: "percent",
  spearman_true_effect: "plain",
  pehe: "points",
  ate_bias: "points",
  policy_value_top: "points",
  qini_expected: "plain",
  qini_observed: "plain",
  auuc_observed: "plain",
  dr_policy_value: "points",
  auc_persuadable: "plain",
};

const PERCENT_POINTS_PER_UNIT = 100;

export function metricKeyOf(key: string): EvaluationMetricKey | null {
  return (EVALUATION_METRIC_KEYS as readonly string[]).includes(key)
    ? (key as EvaluationMetricKey)
    : null;
}

export interface EvaluationMetric {
  key: EvaluationMetricKey;
  value: number | null;
  ciLow: number | null;
  ciHigh: number | null;
}

export interface CurvePoint {
  share: number;
  model: number;
  random: number;
  perfect: number | null;
}

export interface EvaluationDecile {
  decile: number;
  rows: number;
  predictedUplift: number;
  trueUplift: number | null;
  observedUplift: number | null;
  ciLow: number | null;
  ciHigh: number | null;
}

// The evaluation with every number a real number (the API types them
// `number | string`) and metrics the UI has no name for left out.
export interface EvaluationData {
  modelVersion: string;
  learner: string;
  split: string;
  rows: number;
  dataKind: string;
  scenario: string;
  metrics: EvaluationMetric[];
  qini: CurvePoint[];
  uplift: CurvePoint[];
  deciles: EvaluationDecile[];
}

function nullable(value: number | string | null): number | null {
  return value === null ? null : toNumber(value);
}

function curvePoints(
  points: ModelEvaluation["curves"]["qini"]["points"],
): CurvePoint[] {
  return points.map((point) => ({
    share: toNumber(point.share),
    model: toNumber(point.model),
    random: toNumber(point.random),
    perfect: nullable(point.perfect),
  }));
}

export function toEvaluationData(view: ModelEvaluation): EvaluationData {
  const metrics: EvaluationMetric[] = [];
  for (const metric of view.metrics) {
    const key = metricKeyOf(metric.key);
    if (key === null) continue;
    metrics.push({
      key,
      value: nullable(metric.value),
      ciLow: nullable(metric.ciLow),
      ciHigh: nullable(metric.ciHigh),
    });
  }
  return {
    modelVersion: view.modelVersion,
    learner: view.learner,
    split: view.split,
    rows: toNumber(view.rows),
    dataKind: view.dataKind,
    scenario: view.scenario,
    metrics,
    qini: curvePoints(view.curves.qini.points),
    uplift: curvePoints(view.curves.uplift.points),
    deciles: view.deciles.map((decile) => ({
      decile: toNumber(decile.decile),
      rows: toNumber(decile.rows),
      predictedUplift: toNumber(decile.predictedUplift),
      trueUplift: nullable(decile.trueUplift),
      observedUplift: nullable(decile.observedUplift),
      ciLow: nullable(decile.ciLow),
      ciHigh: nullable(decile.ciHigh),
    })),
  };
}

// A probability or share on a 0..100 scale, as the charts and the tables show it.
export function toPercentScale(value: number): number {
  return value * PERCENT_POINTS_PER_UNIT;
}

const PERCENT_DIGITS = 1;
const POINT_DIGITS = 2;
const PLAIN_DIGITS = 3;

// One metric number in its own format. Percent points come without their unit:
// `pointsUnit` is added once by `formatMetricValue` and `formatMetricInterval`.
function metricNumber(
  format: MetricFormat,
  value: number,
  locale: string,
): string {
  switch (format) {
    case "percent":
      return formatNumber(value, locale, {
        style: "percent",
        minimumFractionDigits: PERCENT_DIGITS,
        maximumFractionDigits: PERCENT_DIGITS,
      });
    case "points":
      return formatNumber(toPercentScale(value), locale, {
        maximumFractionDigits: POINT_DIGITS,
      });
    case "plain":
      return formatNumber(value, locale, {
        maximumFractionDigits: PLAIN_DIGITS,
      });
  }
}

function withUnit(text: string, format: MetricFormat, pointsUnit: string) {
  return format === "points" ? `${text} ${pointsUnit}` : text;
}

export function formatMetricValue(
  key: EvaluationMetricKey,
  value: number,
  locale: string,
  pointsUnit: string,
): string {
  const format = METRIC_FORMATS[key];
  return withUnit(metricNumber(format, value, locale), format, pointsUnit);
}

// "low – high" in the metric's format, or null when the interval is unknown.
export function formatMetricInterval(
  metric: EvaluationMetric,
  locale: string,
  pointsUnit: string,
): string | null {
  if (metric.ciLow === null || metric.ciHigh === null) return null;
  const format = METRIC_FORMATS[metric.key];
  const range = `${metricNumber(format, metric.ciLow, locale)} – ${metricNumber(
    format,
    metric.ciHigh,
    locale,
  )}`;
  return withUnit(range, format, pointsUnit);
}

// The point of the curve at the targeted share closest to `share`.
export function curvePointNear(
  points: readonly CurvePoint[],
  share: number,
): CurvePoint | null {
  return points.reduce<CurvePoint | null>(
    (best, point) =>
      best === null ||
      Math.abs(point.share - share) < Math.abs(best.share - share)
        ? point
        : best,
    null,
  );
}
