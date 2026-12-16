"use client";

import { useLocale, useTranslations } from "next-intl";
import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
  type TooltipContentProps,
} from "recharts";

import {
  AXIS_LINE_COLOR,
  AXIS_TICK,
  CHART_MARGIN,
  type SeriesStyle,
} from "@/components/charts/chart-style";
import { ChartTooltip } from "@/components/charts/chart-tooltip";
import { SHARE_TICKS_PERCENT } from "@/features/insights/components/evaluation/series-styles";
import { formatNumber } from "@/lib/formatters";

const VALUE_DIGITS = 2;

export interface CurveSeries {
  key: string;
  name: string;
  style: SeriesStyle;
}

// One row per targeted share, on a 0..100 scale: `share` plus one number per
// series key (null where a curve has no value, for example an unknown perfect
// ranking).
export type CurveRow = { share: number } & Record<string, number | null>;

// Lines over the share of contacts targeted. Used for the Qini curve, the
// cumulative uplift curve and the comparison, which differ only in their series.
export function CurveLineChart({
  rows,
  series,
  yLabel,
}: {
  rows: CurveRow[];
  series: CurveSeries[];
  yLabel: string;
}) {
  const t = useTranslations("insights.scoring.evaluation.charts");
  const locale = useLocale();
  const share = (value: number | string) =>
    formatNumber(Number(value) / 100, locale, { style: "percent" });
  const value = (number: number) =>
    formatNumber(number, locale, { maximumFractionDigits: VALUE_DIGITS });

  return (
    <ResponsiveContainer width="100%" height="100%">
      <LineChart data={rows} margin={CHART_MARGIN}>
        <CartesianGrid stroke={AXIS_LINE_COLOR} vertical={false} />
        <XAxis
          type="number"
          dataKey="share"
          domain={[0, 100]}
          ticks={SHARE_TICKS_PERCENT}
          tickFormatter={share}
          tick={AXIS_TICK}
          stroke={AXIS_LINE_COLOR}
          label={{
            value: t("shareAxis"),
            position: "insideBottom",
            offset: -12,
            fill: AXIS_TICK.fill,
            fontSize: AXIS_TICK.fontSize,
          }}
        />
        <YAxis
          tick={AXIS_TICK}
          stroke={AXIS_LINE_COLOR}
          tickFormatter={value}
          width={48}
          label={{
            value: yLabel,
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
          content={(props: TooltipContentProps) => (
            <ChartTooltip
              {...props}
              formatLabel={(label) =>
                t("tooltipShare", { share: share(label) })
              }
              formatValue={value}
            />
          )}
        />
        {series.map((item) => (
          <Line
            key={item.key}
            dataKey={item.key}
            name={item.name}
            type="monotone"
            stroke={item.style.color}
            strokeWidth={item.style.width}
            strokeDasharray={item.style.dash}
            dot={false}
            activeDot={{ r: 4 }}
            connectNulls={false}
            isAnimationActive={false}
          />
        ))}
      </LineChart>
    </ResponsiveContainer>
  );
}
