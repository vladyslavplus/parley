"use client";

import { useLocale, useTranslations } from "next-intl";
import {
  Bar,
  CartesianGrid,
  ComposedChart,
  ErrorBar,
  Line,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
  type TooltipContentProps,
} from "recharts";

import { ChartFigure } from "@/components/charts/chart-figure";
import {
  AXIS_LINE_COLOR,
  AXIS_TICK,
  CHART_MARGIN,
} from "@/components/charts/chart-style";
import { ChartTooltip } from "@/components/charts/chart-tooltip";
import { SERIES_STYLES } from "@/features/insights/components/evaluation/series-styles";
import {
  toPercentScale,
  type EvaluationDecile,
} from "@/features/insights/lib/evaluation";
import { formatNumber } from "@/lib/formatters";

const VALUE_DIGITS = 2;
const BAR_FILL_OPACITY = 0.3;
const WHISKER_WIDTH = 6;

interface DecileDatum {
  decile: number;
  predicted: number;
  truth: number | null;
  observed: number | null;
  // Distances from the observed value down to the lower bound and up to the
  // upper one, the shape `ErrorBar` reads.
  whisker: [number, number] | undefined;
}

function scaled(value: number | null): number | null {
  return value === null ? null : toPercentScale(value);
}

function toDatum(decile: EvaluationDecile): DecileDatum {
  const observed = scaled(decile.observedUplift);
  const low = scaled(decile.ciLow);
  const high = scaled(decile.ciHigh);
  return {
    decile: decile.decile,
    predicted: toPercentScale(decile.predictedUplift),
    truth: scaled(decile.trueUplift),
    observed,
    whisker:
      observed !== null && low !== null && high !== null
        ? [observed - low, high - observed]
        : undefined,
  };
}

// Predicted, true and observed uplift in each decile of predicted uplift. The
// observed bar carries its 95 % interval as a whisker.
export function DecileChart({ deciles }: { deciles: EvaluationDecile[] }) {
  const t = useTranslations("insights.scoring.evaluation.charts");
  const locale = useLocale();
  const data = deciles.map(toDatum);
  const number = (value: number | null) =>
    value === null
      ? t("unknown")
      : formatNumber(value, locale, { maximumFractionDigits: VALUE_DIGITS });

  const first = data[0];
  const summary = first
    ? t("deciles.summary", {
        predicted: number(first.predicted),
        truth: number(first.truth),
        observed: number(first.observed),
      })
    : t("deciles.title");

  const legend = [
    {
      id: "predicted",
      name: t("series.predicted"),
      style: SERIES_STYLES.predicted,
    },
    { id: "true", name: t("series.true"), style: SERIES_STYLES.true },
    {
      id: "observed",
      name: `${t("series.observed")} (${t("deciles.interval")})`,
      style: { ...SERIES_STYLES.observed, width: 8 },
    },
  ];

  return (
    <ChartFigure
      title={t("deciles.title")}
      description={t("deciles.description")}
      ariaLabel={summary}
      legend={legend}
      tableToggleLabel={t("dataTable")}
      table={{
        caption: t("deciles.tableCaption"),
        head: [
          t("deciles.decile"),
          t("deciles.rows"),
          t("series.predicted"),
          t("series.true"),
          t("series.observed"),
          t("deciles.interval"),
        ],
        rows: deciles.map((decile) => [
          formatNumber(decile.decile, locale),
          formatNumber(decile.rows, locale),
          number(toPercentScale(decile.predictedUplift)),
          number(scaled(decile.trueUplift)),
          number(scaled(decile.observedUplift)),
          decile.ciLow === null || decile.ciHigh === null
            ? t("unknown")
            : `${number(toPercentScale(decile.ciLow))} – ${number(toPercentScale(decile.ciHigh))}`,
        ]),
      }}
    >
      <ResponsiveContainer width="100%" height="100%">
        <ComposedChart data={data} margin={CHART_MARGIN}>
          <CartesianGrid stroke={AXIS_LINE_COLOR} vertical={false} />
          <XAxis
            dataKey="decile"
            tick={AXIS_TICK}
            stroke={AXIS_LINE_COLOR}
            label={{
              value: t("deciles.decile"),
              position: "insideBottom",
              offset: -12,
              fill: AXIS_TICK.fill,
              fontSize: AXIS_TICK.fontSize,
            }}
          />
          <YAxis
            tick={AXIS_TICK}
            stroke={AXIS_LINE_COLOR}
            width={48}
            tickFormatter={(value: number) =>
              formatNumber(value, locale, { maximumFractionDigits: 1 })
            }
            label={{
              value: t("deciles.yAxis"),
              angle: -90,
              position: "insideLeft",
              offset: 4,
              fill: AXIS_TICK.fill,
              fontSize: AXIS_TICK.fontSize,
              style: { textAnchor: "middle" },
            }}
          />
          <Tooltip
            isAnimationActive={false}
            cursor={{ fill: "var(--muted)", opacity: 0.4 }}
            content={(props: TooltipContentProps) => (
              <ChartTooltip
                {...props}
                formatLabel={(label) => `${t("deciles.decile")} ${label}`}
                formatValue={number}
              />
            )}
          />
          <Bar
            dataKey="observed"
            name={t("series.observed")}
            fill={SERIES_STYLES.observed.color}
            fillOpacity={BAR_FILL_OPACITY}
            stroke={SERIES_STYLES.observed.color}
            radius={[3, 3, 0, 0]}
            isAnimationActive={false}
          >
            <ErrorBar
              dataKey="whisker"
              width={WHISKER_WIDTH}
              stroke={SERIES_STYLES.observed.color}
              strokeWidth={1.5}
            />
          </Bar>
          <Line
            dataKey="predicted"
            name={t("series.predicted")}
            type="monotone"
            stroke={SERIES_STYLES.predicted.color}
            strokeWidth={SERIES_STYLES.predicted.width}
            dot={{ r: 3 }}
            isAnimationActive={false}
          />
          <Line
            dataKey="truth"
            name={t("series.true")}
            type="monotone"
            stroke={SERIES_STYLES.true.color}
            strokeWidth={SERIES_STYLES.true.width}
            strokeDasharray={SERIES_STYLES.true.dash}
            dot={{ r: 3 }}
            isAnimationActive={false}
          />
        </ComposedChart>
      </ResponsiveContainer>
    </ChartFigure>
  );
}
