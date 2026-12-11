"use client";

import { parseAsArrayOf, parseAsString, useQueryState } from "nuqs";
import { useLocale, useTranslations } from "next-intl";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { EmptyState } from "@/components/ui/empty-state";
import { InfoHint } from "@/components/ui/info-hint";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTE_PARAMS } from "@/constants/routes";
import { toNumber } from "@/features/campaigns/types";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import {
  CompareQiniChart,
  type ComparedCurve,
} from "@/features/insights/components/evaluation/compare-qini-chart";
import { LearnerLabel } from "@/features/insights/components/learner-label";
import { BackToRegistry } from "@/features/insights/components/model-evaluation-page";
import { useModelEvaluations } from "@/features/insights/hooks/use-evaluation";
import {
  useMlSettings,
  useSaveMlSettings,
} from "@/features/insights/hooks/use-insights";
import { useScoringModels } from "@/features/insights/hooks/use-scoring";
import {
  EVALUATION_METRIC_KEYS,
  formatMetricInterval,
  formatMetricValue,
  toEvaluationData,
  type EvaluationData,
} from "@/features/insights/lib/evaluation";
import { learnerKeyOf } from "@/features/insights/lib/scoring";
import type { ScoringModel } from "@/features/insights/types";
import { useCan } from "@/features/session/components/can";
import { toApiError } from "@/lib/errors";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

// The chosen uplift models side by side: their Qini curves on one chart, their
// metrics in one table, and a "Make active" action per model for admins. The
// versions come from the URL (`?versions=a,b`), set from the registry.
export function ModelComparePage() {
  const t = useTranslations("insights.scoring.compare");
  const tEvaluation = useTranslations("insights.scoring.evaluation");
  const tLearners = useTranslations("insights.scoring.learners");
  const tMl = useTranslations("insights.ml");
  const locale = useLocale();
  const errorText = useErrorText();
  const canManage = useCan(PERMISSIONS.insightsMlManage);
  const settings = useMlSettings(canManage);
  const save = useSaveMlSettings();
  const models = useScoringModels(true);

  const [versionsParam] = useQueryState(
    ROUTE_PARAMS.compareVersions,
    parseAsArrayOf(parseAsString).withDefault([]),
  );
  const requested = [...new Set(versionsParam)];
  const shown = requested.slice(0, LIMITS.maxComparedModels);
  const registry = models.data ?? [];
  const chosen = shown.flatMap((version) => {
    const model = registry.find(
      (item) => item.version === version && item.kind === "uplift",
    );
    return model ? [model] : [];
  });
  const evaluations = useModelEvaluations(chosen.map((model) => model.version));

  async function makeActive(version: string) {
    const current = settings.data;
    if (!current) return;
    try {
      await save.mutateAsync({
        mlEnabled: current.mlEnabled,
        version: toNumber(current.version),
        activeUpliftVersion: version,
      });
      showSuccessToast(t("activated", { version }));
    } catch (error) {
      const code = toApiError(error).code;
      if (code === ERROR_CODES.mlSettingsModelUnknown) {
        showErrorToast(tMl("errors.modelUnknown"));
      } else if (code === ERROR_CODES.mlSettingsVersionConflict) {
        // Changed elsewhere: read the new version so the next try can succeed.
        await settings.refetch();
        showErrorToast(t("conflict"));
      } else {
        showErrorToast(errorText(error));
      }
    }
  }

  const header = (
    <div className="space-y-3">
      <BackToRegistry />
      <div>
        <h1 className="text-xl font-bold tracking-tight text-foreground">
          {t("title")}
        </h1>
        <p className="mt-0.5 text-xs text-muted-foreground">{t("subtitle")}</p>
      </div>
    </div>
  );

  if (models.isPending && !models.data) {
    return (
      <div className="max-w-5xl space-y-4" aria-hidden="true">
        <Skeleton className="h-7 w-56" />
        <Skeleton className="h-72 w-full" />
        <Skeleton className="h-48 w-full" />
      </div>
    );
  }
  if (models.isError && !models.data) {
    return (
      <div className="max-w-5xl space-y-4">
        {header}
        <Alert tone="error">{t("loadFailed")}</Alert>
      </div>
    );
  }

  if (chosen.length < 2) {
    return (
      <div className="max-w-5xl space-y-4">
        {header}
        <EmptyState
          title={requested.length === 0 ? t("noSelection") : t("tooShort")}
        />
      </div>
    );
  }

  const unknownCount = shown.length - chosen.length;
  const loaded = chosen.flatMap((model, index) => {
    const query = evaluations[index];
    return query?.data ? [{ model, data: toEvaluationData(query.data) }] : [];
  });
  const stillLoading = evaluations.some((query) => query.isPending);
  const failed = evaluations.some(
    (query) =>
      query.isError &&
      toApiError(query.error).code !== ERROR_CODES.scoringEvaluationNotFound,
  );
  const scenarios = new Set(loaded.map((item) => item.data.scenario));

  function modelName(model: ScoringModel): string {
    const learner = learnerKeyOf(model.learner);
    return learner
      ? `${tLearners(`${learner}.label`)} · ${model.version}`
      : model.version;
  }

  const curves: ComparedCurve[] = loaded.map(({ model, data }) => ({
    version: model.version,
    name: modelName(model),
    points: data.qini,
  }));
  const dataOf = (version: string): EvaluationData | undefined =>
    loaded.find((item) => item.model.version === version)?.data;
  const metricKeys = EVALUATION_METRIC_KEYS.filter((key) =>
    loaded.some((item) => item.data.metrics.some((m) => m.key === key)),
  );
  const unit = tEvaluation("units.points");

  return (
    <div className="max-w-5xl space-y-6">
      {header}

      {unknownCount > 0 ? (
        <Alert tone="warning">
          {t("unknownVersions", { count: unknownCount })}
        </Alert>
      ) : null}
      {requested.length > shown.length ? (
        <Alert tone="warning">
          {t("tooMany", { max: LIMITS.maxComparedModels })}
        </Alert>
      ) : null}
      {failed ? <Alert tone="error">{t("loadFailed")}</Alert> : null}
      {scenarios.size > 1 ? (
        <Alert tone="warning">{t("scenarioMismatch")}</Alert>
      ) : null}
      <Alert tone="info">{tEvaluation("dataNote")}</Alert>

      {stillLoading ? (
        <Skeleton className="h-72 w-full" aria-hidden="true" />
      ) : curves.length > 0 ? (
        <CompareQiniChart curves={curves} />
      ) : null}

      <section aria-labelledby="compare-metrics" className="space-y-2">
        <h2
          id="compare-metrics"
          className="text-sm font-semibold text-foreground"
        >
          {t("metricsTitle")}
        </h2>
        <div className="overflow-x-auto rounded-[var(--radius-card)] border border-border bg-card">
          <table className="w-full text-left text-xs">
            <caption className="sr-only">{t("metricsCaption")}</caption>
            <thead className="bg-muted/50 align-top text-muted-foreground">
              <tr>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {tEvaluation("metricsSection.metric")}
                </th>
                {chosen.map((model) => (
                  <th
                    key={model.version}
                    scope="col"
                    className="px-4 py-2.5 font-normal"
                  >
                    <p className="font-mono text-[11px] text-foreground">
                      {model.version}
                    </p>
                    <div className="mt-1">
                      <LearnerLabel learner={model.learner} />
                    </div>
                    <div className="mt-2">
                      {model.isActive ? (
                        <span className="font-semibold text-foreground">
                          {t("inUse")}
                        </span>
                      ) : !model.isAvailable ? (
                        <span>{t("unavailable")}</span>
                      ) : canManage ? (
                        <Button
                          type="button"
                          variant="secondary"
                          className="px-3 text-xs"
                          disabled={!settings.data || save.isPending}
                          onClick={() => void makeActive(model.version)}
                        >
                          {save.isPending &&
                          save.variables?.activeUpliftVersion === model.version
                            ? t("makingActive")
                            : t("makeActive")}
                        </Button>
                      ) : null}
                    </div>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {metricKeys.map((key) => (
                <tr key={key} className="align-top">
                  <th scope="row" className="px-4 py-2.5 font-medium">
                    <span className="inline-flex items-center gap-1 text-foreground">
                      {tEvaluation(`metrics.${key}.label`)}
                      <InfoHint>{tEvaluation(`metrics.${key}.hint`)}</InfoHint>
                    </span>
                  </th>
                  {chosen.map((model) => {
                    const data = dataOf(model.version);
                    const metric = data?.metrics.find((m) => m.key === key);
                    const interval = metric
                      ? formatMetricInterval(metric, locale, unit)
                      : null;
                    return (
                      <td
                        key={model.version}
                        className="px-4 py-2.5 tabular-nums"
                      >
                        {metric && metric.value !== null ? (
                          <>
                            <p className="text-foreground">
                              {formatMetricValue(
                                key,
                                metric.value,
                                locale,
                                unit,
                              )}
                            </p>
                            {interval ? (
                              <p className="text-[11px] text-muted-foreground">
                                {interval}
                              </p>
                            ) : null}
                          </>
                        ) : (
                          <span className="text-muted-foreground">
                            {data
                              ? tEvaluation("metricsSection.none")
                              : t("missing")}
                          </span>
                        )}
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
