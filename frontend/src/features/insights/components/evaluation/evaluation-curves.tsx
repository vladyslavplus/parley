"use client";

import { useLocale, useTranslations } from "next-intl";

import { ChartFigure } from "@/components/charts/chart-figure";
import { SERIES_STYLES } from "@/features/insights/components/evaluation/series-styles";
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

// The share of contacts the chart summary reads aloud.
const SUMMARY_SHARE = 0.2;
const VALUE_DIGITS = 2;

type CurveKind = "qini" | "uplift";

// The Qini curve or the cumulative uplift curve of one model: model against
// random targeting and the perfect ranking, on a 0..100 scale.
export function EvaluationCurveChart({
  kind,
  points,
}: {
  kind: CurveKind;
  points: CurvePoint[];
}) {
  const t = useTranslations("insights.scoring.evaluation.charts");
  const locale = useLocale();
  const hasPerfect = points.some((point) => point.perfect !== null);

  const series: CurveSeries[] = [
    { key: "model", name: t("series.model"), style: SERIES_STYLES.model },
    { key: "random", name: t("series.random"), style: SERIES_STYLES.random },
    ...(hasPerfect
      ? [
          {
            key: "perfect",
            name: t("series.perfect"),
            style: SERIES_STYLES.perfect,
          },
        ]
      : []),
  ];
  const rows: CurveRow[] = points.map((point) => ({
    share: toPercentScale(point.share),
    model: toPercentScale(point.model),
    random: toPercentScale(point.random),
    perfect: point.perfect === null ? null : toPercentScale(point.perfect),
  }));

  const number = (value: number | null) =>
    value === null
      ? t("unknown")
      : formatNumber(toPercentScale(value), locale, {
          maximumFractionDigits: VALUE_DIGITS,
        });
  const percent = (share: number) =>
    formatNumber(share, locale, { style: "percent" });

  const near = curvePointNear(points, SUMMARY_SHARE);
  const summary = near
    ? t(`${kind}.summary`, {
        share: percent(near.share),
        model: number(near.model),
        random: number(near.random),
        perfect: number(near.perfect),
      })
    : t(`${kind}.title`);

  return (
    <ChartFigure
      title={t(`${kind}.title`)}
      description={t(`${kind}.description`)}
      ariaLabel={summary}
      tableToggleLabel={t("dataTable")}
      legend={series.map((item) => ({
        id: item.key,
        name: item.name,
        style: item.style,
      }))}
      table={{
        caption: t(`${kind}.tableCaption`),
        head: [t("shareAxis"), ...series.map((item) => item.name)],
        rows: points.map((point) => [
          percent(point.share),
          number(point.model),
          number(point.random),
          ...(hasPerfect ? [number(point.perfect)] : []),
        ]),
      }}
    >
      <CurveLineChart rows={rows} series={series} yLabel={t(`${kind}.yAxis`)} />
    </ChartFigure>
  );
}
