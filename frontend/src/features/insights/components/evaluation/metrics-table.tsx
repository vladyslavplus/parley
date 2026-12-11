"use client";

import { useLocale, useTranslations } from "next-intl";

import { InfoHint } from "@/components/ui/info-hint";
import {
  formatMetricInterval,
  formatMetricValue,
  type EvaluationMetric,
} from "@/features/insights/lib/evaluation";

// The metrics of one evaluation: a human name with a hint, the value in the
// format that suits it, and its 95 % interval when one was computed.
export function MetricsTable({ metrics }: { metrics: EvaluationMetric[] }) {
  const t = useTranslations("insights.scoring.evaluation");
  const locale = useLocale();
  const unit = t("units.points");
  return (
    <div className="overflow-x-auto rounded-[var(--radius-card)] border border-border bg-card">
      <table className="w-full text-left text-xs">
        <caption className="sr-only">{t("metricsSection.caption")}</caption>
        <thead className="bg-muted/50 text-muted-foreground">
          <tr>
            <th scope="col" className="px-4 py-2.5 font-medium">
              {t("metricsSection.metric")}
            </th>
            <th scope="col" className="px-4 py-2.5 font-medium">
              {t("metricsSection.value")}
            </th>
            <th scope="col" className="px-4 py-2.5 font-medium">
              {t("metricsSection.interval")}
            </th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {metrics.map((metric) => (
            <tr key={metric.key}>
              <th scope="row" className="px-4 py-2.5 font-medium">
                <span className="inline-flex items-center gap-1 text-foreground">
                  {t(`metrics.${metric.key}.label`)}
                  <InfoHint>{t(`metrics.${metric.key}.hint`)}</InfoHint>
                </span>
              </th>
              <td className="px-4 py-2.5 tabular-nums text-foreground">
                {metric.value === null
                  ? t("metricsSection.none")
                  : formatMetricValue(metric.key, metric.value, locale, unit)}
              </td>
              <td className="px-4 py-2.5 tabular-nums text-muted-foreground">
                {formatMetricInterval(metric, locale, unit) ??
                  t("metricsSection.none")}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
