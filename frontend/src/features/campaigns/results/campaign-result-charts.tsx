"use client";

import { useLocale, useTranslations } from "next-intl";
import {
  Bar,
  CartesianGrid,
  ComposedChart,
  ErrorBar,
  Line,
  LineChart,
  ReferenceLine,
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
  type SeriesStyle,
} from "@/components/charts/chart-style";
import {
  ChartTooltip,
  type ChartTooltipRowData,
} from "@/components/charts/chart-tooltip";
import { Alert } from "@/components/ui/alert";
import { Skeleton } from "@/components/ui/skeleton";
import { LIMITS } from "@/constants/limits";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { useCampaignResultCharts } from "@/features/campaigns/hooks/use-campaign-delivery";
import {
  toNumber,
  type CampaignResultChartDecile,
  type CampaignResultChartPoint,
} from "@/features/campaigns/types";
import { formatDate, formatNumber } from "@/lib/formatters";

const PERCENT_POINTS = 100;
const Y_AXIS_WIDTH = 48;
const AXIS_LABEL_OFFSET = -12;
const Y_AXIS_LABEL_OFFSET = 4;
const BAR_FILL_OPACITY = 0.3;
const WHISKER_WIDTH = 6;
const WHISKER_STROKE_WIDTH = 1.5;
const CI_STROKE_OPACITY = 0.65;
const ZERO_LINE_DASH = "3 3";
const HOLD_DASH = "4 4";
const SCORE_DIGITS = 2;

const TREATMENT_STYLE: SeriesStyle = { color: "var(--info)", width: 2 };
const HOLDOUT_STYLE: SeriesStyle = {
  color: "var(--muted-foreground)",
  dash: HOLD_DASH,
  width: 2,
};
const LIFT_STYLE: SeriesStyle = { color: "var(--info)", width: 2 };
const INTERVAL_STYLE: SeriesStyle = {
  color: "var(--info)",
  dash: ZERO_LINE_DASH,
  width: 1.5,
};
const DECILE_STYLE: SeriesStyle = { color: "var(--info)", width: 8 };

interface SeriesDatum {
  day: number;
  date: string;
  treatmentRate: number;
  holdoutRate: number;
  liftPp: number;
  ciLowPp: number;
  ciHighPp: number;
}

interface DecileDatum {
  decile: number;
  scoreMin: number | null;
  scoreMax: number | null;
  treatmentCount: number;
  treatmentRate: number | null;
  holdoutCount: number;
  holdoutRate: number | null;
  liftPp: number | null;
  ciLowPp: number | null;
  ciHighPp: number | null;
  whisker: [number, number] | undefined;
}

function nullableNumber(value: number | string | null): number | null {
  return value === null ? null : toNumber(value);
}

function toSeriesDatum(point: CampaignResultChartPoint): SeriesDatum {
  return {
    day: Number(point.day),
    date: point.date,
    treatmentRate: toNumber(point.treatmentRate),
    holdoutRate: toNumber(point.holdoutRate),
    liftPp: toNumber(point.lift) * PERCENT_POINTS,
    ciLowPp: toNumber(point.liftCiLow) * PERCENT_POINTS,
    ciHighPp: toNumber(point.liftCiHigh) * PERCENT_POINTS,
  };
}

function toDecileDatum(decile: CampaignResultChartDecile): DecileDatum {
  const lift = nullableNumber(decile.lift);
  const low = nullableNumber(decile.liftCiLow);
  const high = nullableNumber(decile.liftCiHigh);
  const liftPp = lift === null ? null : lift * PERCENT_POINTS;
  const lowPp = low === null ? null : low * PERCENT_POINTS;
  const highPp = high === null ? null : high * PERCENT_POINTS;
  return {
    decile: Number(decile.decile),
    scoreMin: nullableNumber(decile.scoreMin),
    scoreMax: nullableNumber(decile.scoreMax),
    treatmentCount: toNumber(decile.treatmentCount),
    treatmentRate: nullableNumber(decile.treatmentRate),
    holdoutCount: toNumber(decile.holdoutCount),
    holdoutRate: nullableNumber(decile.holdoutRate),
    liftPp,
    ciLowPp: lowPp,
    ciHighPp: highPp,
    whisker:
      liftPp !== null && lowPp !== null && highPp !== null
        ? [liftPp - lowPp, highPp - liftPp]
        : undefined,
  };
}

function axisLabel(value: string) {
  return {
    value,
    fill: AXIS_TICK.fill,
    fontSize: AXIS_TICK.fontSize,
  };
}

// The three result charts of a campaign: cumulative conversion per arm,
// cumulative lift with its interval, and observed uplift by score decile.
// Renders its own loading and error state; the caller shows it only when a
// final, reliable result exists.
export function CampaignResultCharts({
  campaignId,
  enabled,
}: {
  campaignId: string;
  enabled: boolean;
}) {
  const t = useTranslations("campaigns.results.charts");
  const locale = useLocale();
  const errorText = useErrorText();
  const query = useCampaignResultCharts(campaignId, enabled);

  const formatPercent = (value: number) =>
    formatNumber(value, locale, {
      style: "percent",
      maximumFractionDigits: LIMITS.resultsPercentDigits,
    });
  const formatPoints = (value: number) =>
    formatNumber(value, locale, {
      maximumFractionDigits: LIMITS.resultsPercentDigits,
      signDisplay: "exceptZero",
    });
  const formatPp = (value: number) => `${formatPoints(value)} ${t("units.pp")}`;
  const formatNullablePercent = (value: number | null) =>
    value === null ? t("notAvailable") : formatPercent(value);
  const formatInterval = (low: number | null, high: number | null) =>
    low === null || high === null
      ? t("notAvailable")
      : t("intervalFormat", {
          low: formatPp(low),
          high: formatPp(high),
        });
  const formatScoreRange = (min: number | null, max: number | null) =>
    min === null || max === null
      ? t("notAvailable")
      : `${formatNumber(min, locale, {
          maximumFractionDigits: SCORE_DIGITS,
        })} – ${formatNumber(max, locale, {
          maximumFractionDigits: SCORE_DIGITS,
        })}`;

  if (query.isPending && !query.data) {
    return (
      <div className="space-y-4" aria-hidden="true">
        <Skeleton className="h-80 w-full" />
        <Skeleton className="h-80 w-full" />
        <Skeleton className="h-80 w-full" />
      </div>
    );
  }
  if (query.isError && !query.data) {
    return <Alert tone="error">{errorText(query.error)}</Alert>;
  }
  const charts = query.data;
  if (!charts) return null;

  const series = charts.series.map(toSeriesDatum);
  const deciles = charts.deciles.map(toDecileDatum);
  const hasScoreRange = deciles.some(
    (decile) => decile.scoreMin !== null && decile.scoreMax !== null,
  );
  const expectedValueDeciles = charts.scoreKind === "expected_value";

  return (
    <div className="space-y-4">
      {series.length === 0 ? (
        <p className="rounded-[var(--radius-card)] border border-dashed border-border px-4 py-8 text-center text-sm text-muted-foreground">
          {t("emptySeries")}
        </p>
      ) : (
        <>
          <ChartFigure
            title={t("rates.title")}
            description={t("rates.description")}
            ariaLabel={t("rates.ariaLabel")}
            tableToggleLabel={t("dataTable")}
            legend={[
              {
                id: "treatment",
                name: t("series.treatment"),
                style: TREATMENT_STYLE,
              },
              {
                id: "holdout",
                name: t("series.holdout"),
                style: HOLDOUT_STYLE,
              },
            ]}
            table={{
              caption: t("rates.tableCaption"),
              head: [
                t("rates.day"),
                t("rates.date"),
                t("rates.treatmentRate"),
                t("rates.holdoutRate"),
              ],
              rows: series.map((point) => [
                formatNumber(point.day, locale),
                formatDate(point.date, locale, { timeZone: "UTC" }),
                formatPercent(point.treatmentRate),
                formatPercent(point.holdoutRate),
              ]),
            }}
          >
            <ResponsiveContainer width="100%" height="100%">
              <LineChart data={series} margin={CHART_MARGIN}>
                <CartesianGrid stroke={AXIS_LINE_COLOR} vertical={false} />
                <XAxis
                  dataKey="day"
                  tick={AXIS_TICK}
                  stroke={AXIS_LINE_COLOR}
                  label={{
                    ...axisLabel(t("dayAxis")),
                    position: "insideBottom",
                    offset: AXIS_LABEL_OFFSET,
                  }}
                />
                <YAxis
                  tick={AXIS_TICK}
                  stroke={AXIS_LINE_COLOR}
                  width={Y_AXIS_WIDTH}
                  tickFormatter={(value: number) => formatPercent(value)}
                  label={{
                    ...axisLabel(t("rateAxis")),
                    angle: -90,
                    position: "insideLeft",
                    offset: Y_AXIS_LABEL_OFFSET,
                    style: { textAnchor: "middle" },
                  }}
                />
                <Tooltip
                  isAnimationActive={false}
                  content={(props: TooltipContentProps) => (
                    <ChartTooltip
                      {...props}
                      formatLabel={(label) =>
                        t("dayTooltip", { day: String(label) })
                      }
                      formatValue={(value) => formatPercent(value)}
                    />
                  )}
                />
                <Line
                  dataKey="treatmentRate"
                  name={t("series.treatment")}
                  type="monotone"
                  stroke={TREATMENT_STYLE.color}
                  strokeWidth={TREATMENT_STYLE.width}
                  dot={false}
                  activeDot={{ r: 4 }}
                  isAnimationActive={false}
                />
                <Line
                  dataKey="holdoutRate"
                  name={t("series.holdout")}
                  type="monotone"
                  stroke={HOLDOUT_STYLE.color}
                  strokeWidth={HOLDOUT_STYLE.width}
                  strokeDasharray={HOLDOUT_STYLE.dash}
                  dot={false}
                  activeDot={{ r: 4 }}
                  isAnimationActive={false}
                />
              </LineChart>
            </ResponsiveContainer>
          </ChartFigure>

          <ChartFigure
            title={t("lift.title")}
            description={t("lift.description")}
            ariaLabel={t("lift.ariaLabel")}
            tableToggleLabel={t("dataTable")}
            legend={[
              {
                id: "lift",
                name: t("series.lift"),
                style: LIFT_STYLE,
              },
              {
                id: "interval",
                name: t("series.interval"),
                style: INTERVAL_STYLE,
              },
            ]}
            table={{
              caption: t("lift.tableCaption"),
              head: [
                t("rates.day"),
                t("rates.date"),
                t("lift.lift"),
                t("lift.interval"),
              ],
              rows: series.map((point) => [
                formatNumber(point.day, locale),
                formatDate(point.date, locale, { timeZone: "UTC" }),
                formatPp(point.liftPp),
                formatInterval(point.ciLowPp, point.ciHighPp),
              ]),
            }}
          >
            <ResponsiveContainer width="100%" height="100%">
              <ComposedChart data={series} margin={CHART_MARGIN}>
                <CartesianGrid stroke={AXIS_LINE_COLOR} vertical={false} />
                <XAxis
                  dataKey="day"
                  tick={AXIS_TICK}
                  stroke={AXIS_LINE_COLOR}
                  label={{
                    ...axisLabel(t("dayAxis")),
                    position: "insideBottom",
                    offset: AXIS_LABEL_OFFSET,
                  }}
                />
                <YAxis
                  tick={AXIS_TICK}
                  stroke={AXIS_LINE_COLOR}
                  width={Y_AXIS_WIDTH}
                  tickFormatter={(value: number) => formatPoints(value)}
                  label={{
                    ...axisLabel(t("yAxisPp")),
                    angle: -90,
                    position: "insideLeft",
                    offset: Y_AXIS_LABEL_OFFSET,
                    style: { textAnchor: "middle" },
                  }}
                />
                <ReferenceLine
                  y={0}
                  stroke={AXIS_LINE_COLOR}
                  strokeDasharray={ZERO_LINE_DASH}
                />
                <Tooltip
                  isAnimationActive={false}
                  content={(props: TooltipContentProps) => (
                    <ChartTooltip
                      {...props}
                      formatLabel={(label) =>
                        t("dayTooltip", { day: String(label) })
                      }
                      rows={(payload): ChartTooltipRowData[] => {
                        const datum = payload[0]?.payload as
                          SeriesDatum | undefined;
                        if (!datum) return [];
                        return [
                          {
                            id: "lift",
                            color: LIFT_STYLE.color,
                            name: t("series.lift"),
                            value: formatPp(datum.liftPp),
                          },
                          {
                            id: "interval",
                            name: t("series.interval"),
                            value: formatInterval(
                              datum.ciLowPp,
                              datum.ciHighPp,
                            ),
                          },
                        ];
                      }}
                    />
                  )}
                />
                <Line
                  dataKey="liftPp"
                  name={t("series.lift")}
                  type="monotone"
                  stroke={LIFT_STYLE.color}
                  strokeWidth={LIFT_STYLE.width}
                  dot={false}
                  activeDot={{ r: 4 }}
                  isAnimationActive={false}
                />
                <Line
                  dataKey="ciLowPp"
                  name={t("series.interval")}
                  type="monotone"
                  stroke={INTERVAL_STYLE.color}
                  strokeWidth={INTERVAL_STYLE.width}
                  strokeDasharray={INTERVAL_STYLE.dash}
                  strokeOpacity={CI_STROKE_OPACITY}
                  dot={false}
                  activeDot={{ r: 3 }}
                  isAnimationActive={false}
                />
                <Line
                  dataKey="ciHighPp"
                  name={t("series.interval")}
                  type="monotone"
                  stroke={INTERVAL_STYLE.color}
                  strokeWidth={INTERVAL_STYLE.width}
                  strokeDasharray={INTERVAL_STYLE.dash}
                  strokeOpacity={CI_STROKE_OPACITY}
                  dot={false}
                  activeDot={{ r: 3 }}
                  isAnimationActive={false}
                />
              </ComposedChart>
            </ResponsiveContainer>
          </ChartFigure>
        </>
      )}

      {deciles.length === 0 ? (
        <section className="rounded-[var(--radius-card)] border border-border bg-background p-4">
          <h2 className="text-sm font-semibold text-foreground">
            {t("emptyDecilesTitle")}
          </h2>
          <p className="mt-1 max-w-3xl text-xs text-muted-foreground">
            {t("emptyDeciles", {
              minimum: LIMITS.campaignChartMinimumScoredRecipients,
            })}
          </p>
        </section>
      ) : (
        <ChartFigure
          title={
            expectedValueDeciles
              ? t("decilesExpectedValue.title")
              : t("deciles.title")
          }
          description={
            expectedValueDeciles
              ? t("decilesExpectedValue.description")
              : t("deciles.description")
          }
          ariaLabel={
            expectedValueDeciles
              ? t("decilesExpectedValue.ariaLabel")
              : t("deciles.ariaLabel")
          }
          tableToggleLabel={t("dataTable")}
          legend={[
            {
              id: "observed",
              name: t("deciles.lift"),
              style: DECILE_STYLE,
            },
            {
              id: "interval",
              name: t("deciles.interval"),
              style: INTERVAL_STYLE,
            },
          ]}
          table={{
            caption: expectedValueDeciles
              ? t("decilesExpectedValue.tableCaption")
              : t("deciles.tableCaption"),
            head: [
              t("deciles.decile"),
              ...(hasScoreRange
                ? [
                    expectedValueDeciles
                      ? t("decilesExpectedValue.scoreRange")
                      : t("deciles.scoreRange"),
                  ]
                : []),
              t("deciles.treatmentCount"),
              t("deciles.treatmentRate"),
              t("deciles.holdoutCount"),
              t("deciles.holdoutRate"),
              t("deciles.lift"),
              t("deciles.interval"),
            ],
            rows: deciles.map((decile) => [
              formatNumber(decile.decile, locale),
              ...(hasScoreRange
                ? [formatScoreRange(decile.scoreMin, decile.scoreMax)]
                : []),
              formatNumber(decile.treatmentCount, locale),
              formatNullablePercent(decile.treatmentRate),
              formatNumber(decile.holdoutCount, locale),
              formatNullablePercent(decile.holdoutRate),
              decile.liftPp === null
                ? t("notAvailable")
                : formatPp(decile.liftPp),
              formatInterval(decile.ciLowPp, decile.ciHighPp),
            ]),
          }}
        >
          <ResponsiveContainer width="100%" height="100%">
            <ComposedChart data={deciles} margin={CHART_MARGIN}>
              <CartesianGrid stroke={AXIS_LINE_COLOR} vertical={false} />
              <XAxis
                dataKey="decile"
                tick={AXIS_TICK}
                stroke={AXIS_LINE_COLOR}
                label={{
                  ...axisLabel(
                    expectedValueDeciles
                      ? t("decileAxisExpectedValue")
                      : t("decileAxis"),
                  ),
                  position: "insideBottom",
                  offset: AXIS_LABEL_OFFSET,
                }}
              />
              <YAxis
                tick={AXIS_TICK}
                stroke={AXIS_LINE_COLOR}
                width={Y_AXIS_WIDTH}
                tickFormatter={(value: number) => formatPoints(value)}
                label={{
                  ...axisLabel(t("yAxisPp")),
                  angle: -90,
                  position: "insideLeft",
                  offset: Y_AXIS_LABEL_OFFSET,
                  style: { textAnchor: "middle" },
                }}
              />
              <ReferenceLine
                y={0}
                stroke={AXIS_LINE_COLOR}
                strokeDasharray={ZERO_LINE_DASH}
              />
              <Tooltip
                isAnimationActive={false}
                cursor={{ fill: "var(--muted)", opacity: 0.4 }}
                content={(props: TooltipContentProps) => (
                  <ChartTooltip
                    {...props}
                    formatLabel={(label) =>
                      t("decileTooltip", { decile: String(label) })
                    }
                    rows={(payload): ChartTooltipRowData[] => {
                      const datum = payload[0]?.payload as
                        DecileDatum | undefined;
                      if (!datum) return [];
                      if (
                        datum.liftPp === null ||
                        datum.ciLowPp === null ||
                        datum.ciHighPp === null
                      ) {
                        return [
                          {
                            id: "lift",
                            color: DECILE_STYLE.color,
                            name: t("deciles.lift"),
                            value: t("notAvailable"),
                          },
                        ];
                      }
                      return [
                        {
                          id: "lift",
                          color: DECILE_STYLE.color,
                          name: t("deciles.lift"),
                          value: formatPp(datum.liftPp),
                        },
                        {
                          id: "interval",
                          name: t("deciles.interval"),
                          value: formatInterval(datum.ciLowPp, datum.ciHighPp),
                        },
                      ];
                    }}
                  />
                )}
              />
              <Bar
                dataKey="liftPp"
                name={t("deciles.lift")}
                fill={DECILE_STYLE.color}
                fillOpacity={BAR_FILL_OPACITY}
                stroke={DECILE_STYLE.color}
                radius={[3, 3, 0, 0]}
                isAnimationActive={false}
              >
                <ErrorBar
                  dataKey="whisker"
                  width={WHISKER_WIDTH}
                  stroke={DECILE_STYLE.color}
                  strokeWidth={WHISKER_STROKE_WIDTH}
                />
              </Bar>
            </ComposedChart>
          </ResponsiveContainer>
        </ChartFigure>
      )}
    </div>
  );
}
