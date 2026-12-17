"use client";

import { useQueryClient } from "@tanstack/react-query";
import { Check, CircleMinus, Loader2, TriangleAlert } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { useEffect, useRef, useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { PERMISSIONS } from "@/constants/permissions";
import { queryKeys } from "@/constants/query-keys";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { toNumber } from "@/features/campaigns/types";
import {
  useClvRefitReadiness,
  useClvRefitRun,
  useStartClvRefit,
} from "@/features/insights/hooks/use-clv-refit";
import {
  useMlSettings,
  useSaveMlSettings,
} from "@/features/insights/hooks/use-insights";
import {
  clvRefitErrorKey,
  clvRefitRunErrorKey,
  isScoringRunFinished,
} from "@/features/insights/lib/scoring";
import { useCan } from "@/features/session/components/can";
import { toApiError } from "@/lib/errors";
import { formatNumber } from "@/lib/formatters";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

// Refits a CLV model on the organization's own order history. Readiness is
// visible to everyone who may view ML; only managers can start a run and make
// the trained model active.
export function ClvRefitPanel() {
  const t = useTranslations("insights.scoring");
  const tMl = useTranslations("insights.ml");
  const locale = useLocale();
  const errorText = useErrorText();
  const queryClient = useQueryClient();
  const canManage = useCan(PERMISSIONS.insightsMlManage);
  const readiness = useClvRefitReadiness(true);
  const mlSettings = useMlSettings(canManage);
  const saveSettings = useSaveMlSettings();
  const startRefit = useStartClvRefit();
  const [startedRunId, setStartedRunId] = useState<string | null>(null);
  const [activating, setActivating] = useState(false);
  const processedRun = useRef<string | null>(null);

  const readinessData = readiness.data;
  const trackedRunId =
    readinessData?.activeRunId ??
    startedRunId ??
    readinessData?.latestRun?.id ??
    null;
  const run = useClvRefitRun(trackedRunId);
  const latestRun =
    readinessData?.latestRun?.id === trackedRunId
      ? readinessData.latestRun
      : null;
  const current =
    latestRun !== null && isScoringRunFinished(latestRun.status)
      ? latestRun
      : (run.data ?? latestRun ?? undefined);
  const finished = current ? isScoringRunFinished(current.status) : false;
  const isRunActive = trackedRunId !== null && !finished && !run.isError;
  const completedVersion =
    current?.status === "completed" ? current.modelVersion : null;
  const settings = mlSettings.data;
  const alreadyActive =
    completedVersion !== null &&
    settings !== undefined &&
    (settings.activeClvVersion === completedVersion ||
      settings.effectiveClvVersion === completedVersion);
  const startedHere = current !== undefined && startedRunId === current.id;
  const showCompleted =
    current?.status === "completed" &&
    (startedHere || (settings !== undefined && !alreadyActive));
  const failureKey = clvRefitRunErrorKey(current?.errorCode);
  const failedText = failureKey ? t(failureKey) : t("clvRefit.failed");
  const customersCount = readinessData
    ? Number(readinessData.customersCount)
    : 0;
  const minimumCustomers = readinessData
    ? Number(readinessData.minimumCustomers)
    : 0;
  const maximumCustomers = readinessData
    ? Number(readinessData.maximumCustomers)
    : 0;
  const repeatCustomersCount = readinessData
    ? Number(readinessData.repeatCustomersCount)
    : 0;
  const minimumRepeatCustomers = readinessData
    ? Number(readinessData.minimumRepeatCustomers)
    : 0;
  const tooManyCustomers =
    readinessData !== undefined && customersCount > maximumCustomers;
  const notEnoughData =
    readinessData !== undefined &&
    (customersCount < minimumCustomers ||
      repeatCustomersCount < minimumRepeatCustomers);
  const badge = readinessData
    ? !readinessData.mlEnabled
      ? {
          tone: "neutral" as const,
          variant: "outline" as const,
          icon: CircleMinus,
          label: t("clvRefit.mlDisabled"),
        }
      : isRunActive
        ? {
            tone: "info" as const,
            variant: "filled" as const,
            icon: Loader2,
            label: t("clvRefit.inProgress"),
          }
        : tooManyCustomers
          ? {
              tone: "warning" as const,
              variant: "outline" as const,
              icon: TriangleAlert,
              label: t("clvRefit.limitExceeded"),
            }
          : notEnoughData || !readinessData.ready
            ? {
                tone: "neutral" as const,
                variant: "outline" as const,
                icon: CircleMinus,
                label: t("clvRefit.insufficient"),
              }
            : {
                tone: "success" as const,
                variant: "filled" as const,
                icon: Check,
                label: t("clvRefit.ready"),
              }
    : null;
  const startFailureKey = startRefit.isError
    ? clvRefitErrorKey(toApiError(startRefit.error).code)
    : null;
  const startFailure = startRefit.isError
    ? startFailureKey
      ? t(startFailureKey)
      : errorText(startRefit.error)
    : null;

  // When the tracked run finishes, refresh the readiness it belongs to and,
  // once a model exists, the registry and scoring status. The stamp keeps the
  // invalidation to once per finished run.
  useEffect(() => {
    if (!current || !isScoringRunFinished(current.status)) return;
    const stamp = `${current.id}:${current.status}`;
    if (processedRun.current === stamp) return;
    processedRun.current = stamp;
    void queryClient.invalidateQueries({
      queryKey: queryKeys.insightsClvRefitReadiness(),
    });
    if (current.status === "completed") {
      void queryClient.invalidateQueries({
        queryKey: queryKeys.insightsModels(),
      });
      void queryClient.invalidateQueries({
        queryKey: queryKeys.insightsScoringStatus(),
      });
    }
  }, [current, queryClient]);

  function countText(value: number | string): string {
    return formatNumber(Number(value), locale);
  }

  function startRun() {
    startRefit.mutate(undefined, {
      onSuccess: (created) => setStartedRunId(created.id),
      onError: (error) => {
        if (toApiError(error).code === ERROR_CODES.clvRefitAlreadyRunning) {
          void queryClient.invalidateQueries({
            queryKey: queryKeys.insightsClvRefitReadiness(),
          });
        }
      },
    });
  }

  async function makeActive(version: string) {
    if (!settings) return;
    setActivating(true);
    try {
      await saveSettings.mutateAsync({
        mlEnabled: settings.mlEnabled,
        version: toNumber(settings.version),
        activeClvVersion: version,
      });
      showSuccessToast(t("registry.activated", { version }));
    } catch (error) {
      const code = toApiError(error).code;
      if (code === ERROR_CODES.mlSettingsModelUnknown) {
        showErrorToast(tMl("errors.modelUnknown"));
      } else if (code === ERROR_CODES.mlSettingsVersionConflict) {
        await mlSettings.refetch();
        showErrorToast(t("registry.conflict"));
      } else {
        showErrorToast(errorText(error));
      }
    } finally {
      setActivating(false);
    }
  }

  return (
    <section
      aria-labelledby="clv-refit-title"
      className="space-y-4 rounded-[var(--radius-card)] border border-border bg-card p-4"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="space-y-0.5">
          <h2
            id="clv-refit-title"
            className="text-sm font-semibold text-foreground"
          >
            {t("clvRefit.title")}
          </h2>
          <p className="max-w-2xl text-xs text-muted-foreground">
            {t("clvRefit.subtitle")}
          </p>
        </div>
        {badge ? (
          <Badge
            tone={badge.tone}
            variant={badge.variant}
            shape="pill"
            icon={badge.icon}
          >
            {badge.label}
          </Badge>
        ) : null}
      </div>

      {readiness.isPending && !readiness.data ? (
        <div className="grid gap-3 sm:grid-cols-2" aria-hidden="true">
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
        </div>
      ) : readiness.isError && !readiness.data ? (
        <Alert tone="error">{errorText(readiness.error)}</Alert>
      ) : readinessData ? (
        <div className="space-y-2">
          <dl className="grid gap-3 sm:grid-cols-2">
            <div className="rounded-[var(--radius-control)] border border-border bg-background px-3 py-2">
              <dt className="text-[11px] text-muted-foreground">
                {t("clvRefit.customers")}
              </dt>
              <dd className="text-sm font-semibold tabular-nums text-foreground">
                {countText(readinessData.customersCount)} /{" "}
                {countText(readinessData.minimumCustomers)}
              </dd>
            </div>
            <div className="rounded-[var(--radius-control)] border border-border bg-background px-3 py-2">
              <dt className="text-[11px] text-muted-foreground">
                {t("clvRefit.repeatCustomers")}
              </dt>
              <dd className="text-sm font-semibold tabular-nums text-foreground">
                {countText(readinessData.repeatCustomersCount)} /{" "}
                {countText(readinessData.minimumRepeatCustomers)}
              </dd>
            </div>
          </dl>
          <p
            className={
              tooManyCustomers
                ? "text-[11px] text-warning"
                : "text-[11px] text-muted-foreground"
            }
          >
            {t("clvRefit.customerLimit", {
              maximum: countText(readinessData.maximumCustomers),
            })}
          </p>
        </div>
      ) : null}

      {canManage && readinessData ? (
        <div>
          <Button
            type="button"
            variant="secondary"
            className="px-3 text-xs"
            disabled={
              !readinessData.ready ||
              !readinessData.mlEnabled ||
              tooManyCustomers ||
              isRunActive ||
              startRefit.isPending
            }
            onClick={startRun}
          >
            {startRefit.isPending
              ? t("clvRefit.starting")
              : t("clvRefit.start")}
          </Button>
        </div>
      ) : null}

      {trackedRunId !== null && current && !finished ? (
        <p
          className="flex items-center gap-1.5 text-xs text-muted-foreground"
          role="status"
          aria-live="polite"
        >
          <Loader2
            className="h-3 w-3 animate-spin motion-reduce:animate-none"
            aria-hidden="true"
          />
          {current.status === "queued"
            ? t("clvRefit.queued")
            : t("clvRefit.running")}
        </p>
      ) : null}

      {startFailure ? <Alert tone="error">{startFailure}</Alert> : null}
      {run.isError ? <Alert tone="error">{errorText(run.error)}</Alert> : null}
      {current?.status === "failed" ? (
        <Alert tone="error">{failedText}</Alert>
      ) : null}
      {showCompleted ? (
        <Alert tone="success">
          <div className="space-y-2">
            <p className="font-medium">
              {completedVersion
                ? t("clvRefit.completed", { version: completedVersion })
                : t("clvRefit.completedGeneric")}
            </p>
            <p className="text-xs tabular-nums">
              {t("clvRefit.completedCounts", {
                customers: Number(current.customersUsed),
                repeat: Number(current.repeatCustomersUsed),
              })}
            </p>
            {canManage && completedVersion !== null && !alreadyActive ? (
              <Button
                type="button"
                variant="secondary"
                className="h-6 gap-1 px-2 text-[11px]"
                disabled={activating || saveSettings.isPending || !settings}
                aria-label={t("registry.makeActiveFor", {
                  version: completedVersion,
                })}
                onClick={() => void makeActive(completedVersion)}
              >
                {activating ? (
                  <Loader2
                    className="h-3 w-3 animate-spin motion-reduce:animate-none"
                    aria-hidden="true"
                  />
                ) : null}
                {activating
                  ? t("registry.makingActive")
                  : t("registry.makeActive")}
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : null}
    </section>
  );
}
