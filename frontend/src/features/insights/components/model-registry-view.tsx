"use client";

import { BadgeCheck, Building2, Loader2 } from "lucide-react";
import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";

import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { InfoHint } from "@/components/ui/info-hint";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { modelCompareRoute, modelEvaluationRoute } from "@/constants/routes";
import { ClvRefitPanel } from "@/features/insights/components/clv-refit-panel";
import { LearnerLabel } from "@/features/insights/components/learner-label";
import { ProvenanceBadge } from "@/features/insights/components/provenance-badge";
import { ScoringRunPanel } from "@/features/insights/components/scoring-run-panel";
import {
  useMlSettings,
  useSaveMlSettings,
} from "@/features/insights/hooks/use-insights";
import {
  useMlStatus,
  useScoringModels,
  useSyncScoringModels,
} from "@/features/insights/hooks/use-scoring";
import {
  metricLines,
  registryMetricNameOf,
  scoringErrorKey,
} from "@/features/insights/lib/scoring";
import type { ScoringModel } from "@/features/insights/types";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { toNumber } from "@/features/campaigns/types";
import { toApiError } from "@/lib/errors";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";
import { useCan } from "@/features/session/components/can";
import { Alert } from "@/components/ui/alert";
import { Link } from "@/i18n/navigation";
import { formatDateTime, formatNumber } from "@/lib/formatters";

// The registry: every synced scoring model, its source, when it was
// trained and synced, its metrics, and which one is in use. Running scoring sits
// here too, for users who may run it.
export function ModelRegistryView() {
  const t = useTranslations("insights.scoring.registry");
  const locale = useLocale();
  const canView = useCan(PERMISSIONS.insightsMlView);
  const canRun = useCan(PERMISSIONS.insightsMlRun);
  const canManage = useCan(PERMISSIONS.insightsMlManage);
  const sync = useSyncScoringModels();
  const tScoring = useTranslations("insights.scoring");
  const tMl = useTranslations("insights.ml");
  const tLearners = useTranslations("insights.scoring.learners");
  const tHints = useTranslations("hints");
  const tNames = useTranslations("insights.scoring.registry.metricNames");
  const errorText = useErrorText();
  // The uplift versions ticked for comparison, in the order they were ticked.
  const [selected, setSelected] = useState<string[]>([]);
  const [activating, setActivating] = useState<string | null>(null);
  const mlSettings = useMlSettings(canManage);
  const saveSettings = useSaveMlSettings();

  // Re-reads the registry from the scoring service; a service that cannot be
  // reached gets its own friendly message.
  function syncModels() {
    sync.mutate(undefined, {
      onSuccess: (result) =>
        showSuccessToast(t("sync.synced", { count: Number(result.synced) })),
      onError: (error) => {
        const key = scoringErrorKey(toApiError(error).code);
        showErrorToast(key ? tScoring(key) : t("loadFailed"));
      },
    });
  }
  function toggleSelected(version: string) {
    setSelected((current) =>
      current.includes(version)
        ? current.filter((item) => item !== version)
        : [...current, version],
    );
  }
  async function makeActive(model: ScoringModel) {
    const settings = mlSettings.data;
    if (!settings) return;
    setActivating(model.version);
    try {
      await saveSettings.mutateAsync({
        mlEnabled: settings.mlEnabled,
        version: toNumber(settings.version),
        ...(model.kind === "uplift"
          ? { activeUpliftVersion: model.version }
          : { activeClvVersion: model.version }),
      });
      showSuccessToast(t("activated", { version: model.version }));
    } catch (error) {
      const code = toApiError(error).code;
      if (code === ERROR_CODES.mlSettingsModelUnknown) {
        showErrorToast(tMl("errors.modelUnknown"));
      } else if (code === ERROR_CODES.mlSettingsVersionConflict) {
        // Changed elsewhere: read the new version so the next try can succeed.
        await mlSettings.refetch();
        showErrorToast(t("conflict"));
      } else {
        showErrorToast(errorText(error));
      }
    } finally {
      setActivating(null);
    }
  }

  // A stored metric name in plain words; a name the app does not know stays as
  // stored.
  function metricName(segment: string): string {
    const known = registryMetricNameOf(segment);
    return known ? tNames(known) : segment;
  }

  const models = useScoringModels(true);
  const status = useMlStatus(canRun);

  if (models.isPending && !models.data) {
    return (
      <div className="space-y-3" aria-hidden="true">
        <Skeleton className="h-7 w-48" />
        <Skeleton className="h-40 w-full" />
      </div>
    );
  }
  if (models.isError && !models.data) {
    return <Alert tone="error">{t("loadFailed")}</Alert>;
  }
  const rows = models.data ?? [];

  return (
    <div className="max-w-5xl space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-xl font-bold tracking-tight text-foreground">
            {t("title")}
          </h1>
          <p className="mt-0.5 flex items-center gap-1.5 text-xs text-muted-foreground">
            <span>{t("subtitle")}</span>
            <InfoHint>{tHints("modelRegistry")}</InfoHint>
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {selected.length >= 2 ? (
            <Link
              href={modelCompareRoute(selected)}
              className={buttonVariants({
                variant: "secondary",
                className: "px-3 text-xs",
              })}
            >
              {t("compare", { count: selected.length })}
            </Link>
          ) : (
            <Button
              type="button"
              variant="secondary"
              className="px-3 text-xs"
              disabled
              title={t("compareHint", { max: LIMITS.maxComparedModels })}
            >
              {t("compare", { count: selected.length })}
            </Button>
          )}
          {canManage ? (
            <Button
              type="button"
              variant="secondary"
              className="px-3 text-xs"
              onClick={syncModels}
              disabled={sync.isPending}
            >
              {sync.isPending ? t("sync.syncing") : t("sync.button")}
            </Button>
          ) : null}
        </div>
      </div>

      {rows.length === 0 ? (
        <p className="rounded-[var(--radius-card)] border border-border bg-card p-4 text-xs text-muted-foreground">
          {t("empty")}
        </p>
      ) : (
        <div className="overflow-x-auto rounded-[var(--radius-card)] border border-border bg-card">
          <table className="w-full text-left text-xs">
            <thead className="bg-muted/50 text-muted-foreground">
              <tr>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.select")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.model")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {tLearners("column")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  <span className="inline-flex items-center gap-1">
                    {t("columns.provenance")}
                    <InfoHint>{tHints("provenance")}</InfoHint>
                  </span>
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.trained")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.synced")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.active")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.metrics")}
                </th>
                <th scope="col" className="px-4 py-2.5 font-medium">
                  {t("columns.actions")}
                </th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {rows.map((model) => {
                const lines = metricLines(model.metrics);
                const isUplift = model.kind === "uplift";
                const isSelected = selected.includes(model.version);
                const selectionFull =
                  !isSelected && selected.length >= LIMITS.maxComparedModels;
                return (
                  <tr
                    key={`${model.modelName}-${model.version}`}
                    className="align-top"
                  >
                    <td className="px-4 py-3">
                      {isUplift ? (
                        <input
                          type="checkbox"
                          checked={isSelected}
                          disabled={selectionFull}
                          title={
                            selectionFull
                              ? t("selectionFull", {
                                  max: LIMITS.maxComparedModels,
                                })
                              : undefined
                          }
                          onChange={() => toggleSelected(model.version)}
                          aria-label={t("selectModel", {
                            version: model.version,
                          })}
                          className="h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
                        />
                      ) : null}
                    </td>
                    <td className="px-4 py-3">
                      <p className="font-medium text-foreground">
                        {t(`kinds.${model.kind as "uplift"}`)} ·{" "}
                        <span className="font-mono text-[11px]">
                          {model.modelName}
                        </span>
                      </p>
                      <p className="font-mono text-[11px] text-muted-foreground">
                        {model.version}
                      </p>
                      <p className="text-[11px] text-muted-foreground">
                        {t("featureSchema", {
                          version: formatNumber(
                            Number(model.featureSchemaVersion),
                          ),
                        })}
                      </p>
                      {model.isOrganizationOwned || model.isDefault ? (
                        <div className="mt-1.5 flex flex-wrap items-center gap-1.5">
                          {model.isOrganizationOwned ? (
                            <Badge
                              tone="info"
                              variant="outline"
                              shape="pill"
                              icon={Building2}
                            >
                              {t("organizationOwned")}
                            </Badge>
                          ) : null}
                          {model.isDefault ? (
                            <Badge
                              tone="info"
                              variant="outline"
                              shape="pill"
                              icon={BadgeCheck}
                            >
                              {tScoring("serviceDefault")}
                            </Badge>
                          ) : null}
                        </div>
                      ) : null}
                    </td>
                    <td className="px-4 py-3">
                      <LearnerLabel learner={model.learner} />
                    </td>
                    <td className="px-4 py-3">
                      <ProvenanceBadge provenance={model.provenance} />
                    </td>
                    <td className="px-4 py-3 tabular-nums text-muted-foreground">
                      {formatDateTime(model.trainedAt, locale)}
                    </td>
                    <td className="px-4 py-3 tabular-nums text-muted-foreground">
                      {formatDateTime(model.syncedAt, locale)}
                    </td>
                    <td className="px-4 py-3">
                      {model.isActive ? (
                        <span className="whitespace-nowrap font-semibold text-foreground">
                          {t("activeYes")}
                        </span>
                      ) : model.isAvailable ? (
                        <span className="whitespace-nowrap text-muted-foreground">
                          {t("activeNo")}
                        </span>
                      ) : (
                        <span className="whitespace-nowrap text-muted-foreground">
                          {t("unavailable")}
                        </span>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      {lines.length === 0 ? (
                        <span className="text-muted-foreground">
                          {t("noMetrics")}
                        </span>
                      ) : (
                        <details className="group">
                          <summary className="cursor-pointer text-foreground underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
                            {t("metricsCount", { count: lines.length })}
                          </summary>
                          <ul className="mt-2 space-y-0.5 tabular-nums text-muted-foreground">
                            {lines.map((line) => (
                              <li key={line.path.join(".")}>
                                {line.path.map(metricName).join(" · ")}:{" "}
                                {formatNumber(line.value, locale, {
                                  maximumFractionDigits: 3,
                                })}
                              </li>
                            ))}
                          </ul>
                        </details>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      <div className="flex flex-wrap items-center gap-2">
                        {isUplift ? (
                          <Link
                            href={modelEvaluationRoute(model.version)}
                            aria-label={t("openEvaluationFor", {
                              version: model.version,
                            })}
                            className="whitespace-nowrap rounded-sm font-medium text-info underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                          >
                            {t("openEvaluation")}
                          </Link>
                        ) : null}
                        {canManage && model.isAvailable && !model.isActive ? (
                          <Button
                            type="button"
                            variant="secondary"
                            className="h-6 gap-1 px-2 text-[11px]"
                            disabled={
                              activating !== null ||
                              saveSettings.isPending ||
                              !mlSettings.data
                            }
                            aria-label={t("makeActiveFor", {
                              version: model.version,
                            })}
                            onClick={() => void makeActive(model)}
                          >
                            {activating === model.version ? (
                              <Loader2 className="h-3 w-3 animate-spin motion-reduce:animate-none" />
                            ) : null}
                            {activating === model.version
                              ? t("makingActive")
                              : t("makeActive")}
                          </Button>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {canRun ? (
        <ScoringRunPanel mlStatus={status.data?.mlStatus} models={rows} />
      ) : null}
      {canView ? <ClvRefitPanel /> : null}
    </div>
  );
}
