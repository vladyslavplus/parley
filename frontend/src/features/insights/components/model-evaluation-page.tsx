"use client";

import { ArrowLeft, BadgeCheck } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";

import { Alert } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { EmptyState } from "@/components/ui/empty-state";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { ROUTES } from "@/constants/routes";
import { DecileChart } from "@/features/insights/components/evaluation/decile-chart";
import { EvaluationCurveChart } from "@/features/insights/components/evaluation/evaluation-curves";
import { MetricsTable } from "@/features/insights/components/evaluation/metrics-table";
import { LearnerLabel } from "@/features/insights/components/learner-label";
import { ProvenanceBadge } from "@/features/insights/components/provenance-badge";
import { useModelEvaluation } from "@/features/insights/hooks/use-evaluation";
import { useScoringModels } from "@/features/insights/hooks/use-scoring";
import { toEvaluationData } from "@/features/insights/lib/evaluation";
import { Link } from "@/i18n/navigation";
import { toApiError } from "@/lib/errors";
import { formatNumber } from "@/lib/formatters";

export function EvaluationSkeleton() {
  return (
    <div className="max-w-5xl space-y-4" aria-hidden="true">
      <Skeleton className="h-7 w-64" />
      <Skeleton className="h-10 w-full" />
      <Skeleton className="h-56 w-full" />
      <Skeleton className="h-72 w-full" />
    </div>
  );
}

export function BackToRegistry() {
  const t = useTranslations("insights.scoring.evaluation");
  return (
    <Link
      href={ROUTES.settingsMlModels}
      className="inline-flex items-center gap-1 rounded-sm text-xs font-medium text-info underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
    >
      <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
      {t("back")}
    </Link>
  );
}

// The evaluation report of one model version: where its numbers come from,
// its metrics with intervals, and the Qini, uplift and decile charts. A model
// without a report (lifetime value, demo) gets an explanation instead.
export function ModelEvaluationPage({ version }: { version: string }) {
  const t = useTranslations("insights.scoring.evaluation");
  const tScoring = useTranslations("insights.scoring");
  const locale = useLocale();
  const evaluation = useModelEvaluation(version);
  const models = useScoringModels(true);

  if (evaluation.isPending && !evaluation.data) return <EvaluationSkeleton />;

  if (evaluation.isError && !evaluation.data) {
    const missing =
      toApiError(evaluation.error).code ===
      ERROR_CODES.scoringEvaluationNotFound;
    return (
      <div className="max-w-5xl space-y-4">
        <BackToRegistry />
        {missing ? (
          <EmptyState
            title={t("empty.title")}
            description={t("empty.description")}
          />
        ) : (
          <Alert tone="error">{t("loadFailed")}</Alert>
        )}
      </div>
    );
  }
  if (!evaluation.data) return null;

  const data = toEvaluationData(evaluation.data);
  const model = models.data?.find((item) => item.version === data.modelVersion);

  return (
    <div className="max-w-5xl space-y-6">
      <BackToRegistry />
      <div>
        <h1 className="text-xl font-bold tracking-tight text-foreground">
          {t("title")}
        </h1>
        <p className="mt-0.5 font-mono text-[11px] text-muted-foreground">
          {data.modelVersion}
        </p>
        <div className="mt-2 flex flex-wrap items-center gap-2">
          <LearnerLabel learner={data.learner} />
          {model?.isDefault ? (
            <Badge tone="info" variant="outline" shape="pill" icon={BadgeCheck}>
              {tScoring("serviceDefault")}
            </Badge>
          ) : null}
          <ProvenanceBadge provenance={data.dataKind} />
        </div>
        <dl className="mt-3 flex flex-wrap gap-x-6 gap-y-1 text-xs">
          <div className="flex gap-1.5">
            <dt className="text-muted-foreground">{t("meta.scenario")}</dt>
            <dd className="font-mono text-[11px] text-foreground">
              {data.scenario}
            </dd>
          </div>
          <div className="flex gap-1.5">
            <dt className="text-muted-foreground">{t("meta.split")}</dt>
            <dd className="text-foreground">
              {t("meta.splitValue", { split: data.split })}
            </dd>
          </div>
          <div className="flex gap-1.5">
            <dt className="text-muted-foreground">{t("meta.rows")}</dt>
            <dd className="tabular-nums text-foreground">
              {formatNumber(data.rows, locale)}
            </dd>
          </div>
        </dl>
      </div>

      <Alert tone="info">{t("dataNote")}</Alert>

      <section aria-labelledby="evaluation-metrics" className="space-y-2">
        <div>
          <h2
            id="evaluation-metrics"
            className="text-sm font-semibold text-foreground"
          >
            {t("metricsSection.title")}
          </h2>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t("metricsSection.subtitle")}
          </p>
        </div>
        <MetricsTable metrics={data.metrics} />
      </section>

      <EvaluationCurveChart kind="qini" points={data.qini} />
      <EvaluationCurveChart kind="uplift" points={data.uplift} />
      <DecileChart deciles={data.deciles} />
    </div>
  );
}
