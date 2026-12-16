"use client";

import { useLocale, useTranslations } from "next-intl";

import { ChartFigure } from "@/components/charts/chart-figure";
import {
  COMPARE_STYLES,
  SERIES_STYLES,
} from "@/features/insights/components/evaluation/series-styles";
import {
  CurveLineChart,
  type CurveRow,
  type CurveSeries,
} from "@/features/insights/components/evaluation/curve-line-chart";
import {
  curvePointNear,
  toPercentScale,
  type CurvePoint,
} from "@/features/insights/lib/evaluation";
import { formatNumber } from "@/lib/formatters";

const SUMMARY_SHARE = 0.2;
const VALUE_DIGITS = 2;
const RANDOM_KEY = "random";

export interface ComparedCurve {
  version: string;
  // Shown in the legend: the learner name and the version.
  name: string;
  points: CurvePoint[];
}

const seriesKey = (index: number) => `model${index}`;

// The Qini curves of every compared model on one chart, with random targeting
// (taken from the first model, since it is the same for one split) for scale.
export function CompareQiniChart({ curves }: { curves: ComparedCurve[] }) {
  const t = useTranslations("insights.scoring.compare.chart");
  const tCharts = useTranslations("insights.scoring.evaluation.charts");
  const locale = useLocale();

  const series: CurveSeries[] = [
    ...curves.map((curve, index) => ({
      key: seriesKey(index),
      name: curve.name,
      style: COMPARE_STYLES[index] ?? COMPARE_STYLES[0],
    })),
    { key: RANDOM_KEY, name: t("randomFrom"), style: SERIES_STYLES.random },
  ];

  const shares = [
    ...new Set(curves.flatMap((curve) => curve.points.map((p) => p.share))),
  ].sort((a, b) => a - b);
  const valueAt = (curve: ComparedCurve | undefined, share: number) =>
    curve?.points.find((point) => point.share === share) ?? null;

  const rows: CurveRow[] = shares.map((share) => {
    const row: CurveRow = {
      share: toPercentScale(share),
      [RANDOM_KEY]: (() => {
        const random = valueAt(curves[0], share)?.random;
        return random === undefined ? null : toPercentScale(random);
      })(),
    };
    curves.forEach((curve, index) => {
      const point = valueAt(curve, share);
      row[seriesKey(index)] = point ? toPercentScale(point.model) : null;
    });
    return row;
  });

  const number = (value: number | null) =>
    value === null
      ? tCharts("unknown")
      : formatNumber(toPercentScale(value), locale, {
          maximumFractionDigits: VALUE_DIGITS,
        });
  const percent = (share: number) =>
    formatNumber(share, locale, { style: "percent" });

  const summaryShare = curvePointNear(curves[0]?.points ?? [], SUMMARY_SHARE);
  const summary = t("summary", {
    count: curves.length,
    share: percent(SUMMARY_SHARE),
    values: curves
      .map((curve) => {
        const point = summaryShare
          ? curvePointNear(curve.points, summaryShare.share)
          : null;
        return `${curve.name}: ${number(point?.model ?? null)}`;
      })
      .join(", "),
  });

  return (
    <ChartFigure
      title={t("title")}
      description={t("description")}
      ariaLabel={summary}
      tableToggleLabel={tCharts("dataTable")}
      legend={series.map((item) => ({
        id: item.key,
        name: item.name,
        style: item.style,
      }))}
      table={{
        caption: t("tableCaption"),
        head: [tCharts("shareAxis"), ...series.map((item) => item.name)],
        rows: shares.map((share) => [
          percent(share),
          ...curves.map((curve) =>
            number(valueAt(curve, share)?.model ?? null),
          ),
          number(valueAt(curves[0], share)?.random ?? null),
        ]),
      }}
    >
      <CurveLineChart
        rows={rows}
        series={series}
        yLabel={tCharts("qini.yAxis")}
      />
    </ChartFigure>
  );
}
