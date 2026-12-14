"use client";

import { Loader2, RefreshCw } from "lucide-react";
import { useTranslations } from "next-intl";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { CrmImportJob, CrmImportRunPhase } from "@/features/imports/types";

interface RunStepProps {
  phase: CrmImportRunPhase;
  job: CrmImportJob | null;
  errorMessage: string | null;
  totalRowsFallback: number;
  onRetry: () => void;
}

export function RunStep({
  phase,
  job,
  errorMessage,
  totalRowsFallback,
  onRetry,
}: RunStepProps) {
  const t = useTranslations("crm.import");

  const isPending =
    phase === "starting" || phase === "queued" || phase === "running";
  const total = job ? Number(job.totalRows) : totalRowsFallback;
  const processed = job ? Number(job.processedRows) : 0;
  const created = Number(job?.createdRows ?? 0);
  const updated = Number(job?.updatedRows ?? 0);
  const skipped = Number(job?.skippedRows ?? 0);
  const failed = Number(job?.failedRows ?? 0);
  const percent =
    total > 0 ? Math.min(100, Math.round((processed / total) * 100)) : 0;

  let announcement = "";
  if (phase === "starting") announcement = t("run.announcements.starting");
  else if (phase === "queued") announcement = t("run.announcements.queued");
  else if (phase === "running") {
    announcement = t("run.announcements.running", { processed, total });
  } else if (phase === "completed") {
    announcement = t("run.announcements.completed", { processed, total });
  } else if (
    phase === "failed" ||
    phase === "pollFailed" ||
    phase === "expired"
  ) {
    announcement = errorMessage ?? t(`run.phase.${phase}`);
  }

  const counters = [
    { key: "created", label: t("run.counters.created"), value: created },
    { key: "updated", label: t("run.counters.updated"), value: updated },
    { key: "skipped", label: t("run.counters.skipped"), value: skipped },
    { key: "failed", label: t("run.counters.failed"), value: failed },
  ];

  return (
    <div className="space-y-4">
      <div className="sr-only" aria-live="polite" role="status">
        {announcement}
      </div>

      {phase === "failed" || phase === "expired" ? (
        <Alert tone="error">
          <span className="flex flex-wrap items-center gap-3">
            <span>{errorMessage ?? t(`run.phase.${phase}`)}</span>
            <Button
              type="button"
              variant="secondary"
              className="gap-1.5 px-3 text-xs"
              onClick={onRetry}
            >
              <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
              <span>{t("run.retry")}</span>
            </Button>
          </span>
        </Alert>
      ) : null}

      {phase === "pollFailed" ? (
        <Alert tone="warning">
          <span className="flex flex-wrap items-center gap-3">
            <span className="space-y-0.5">
              <span className="block">{t("run.pollFailed")}</span>
              {errorMessage ? (
                <span className="block text-xs text-muted-foreground">
                  {errorMessage}
                </span>
              ) : null}
            </span>
            <Button
              type="button"
              variant="secondary"
              className="gap-1.5 px-3 text-xs"
              onClick={onRetry}
            >
              <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
              <span>{t("run.retryPoll")}</span>
            </Button>
          </span>
        </Alert>
      ) : null}

      {phase === "idle" ? (
        <Button
          type="button"
          variant="primary"
          className="gap-1.5 px-3 text-xs"
          onClick={onRetry}
        >
          {t("run.start")}
        </Button>
      ) : null}

      {phase !== "idle" ? (
        <>
          <div className="space-y-2">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                {isPending ? (
                  <Loader2
                    className="h-4 w-4 animate-spin text-info motion-reduce:animate-none"
                    aria-hidden="true"
                  />
                ) : null}
                <p className="text-sm font-medium text-foreground">
                  {t(`run.phase.${phase}`)}
                </p>
              </div>
              <p className="text-xs text-muted-foreground tabular-nums">
                {processed} / {total}
              </p>
            </div>
            <div
              role="progressbar"
              aria-label={t("run.progressLabel")}
              aria-valuemin={0}
              aria-valuenow={processed}
              aria-valuemax={total}
              className="h-2 w-full overflow-hidden rounded-full bg-muted"
            >
              <div
                className="h-full rounded-full bg-primary transition-[width] duration-[var(--duration-normal)] ease-[var(--ease-default)] motion-reduce:transition-none"
                style={{ width: `${percent}%` }}
              />
            </div>
            <p className="text-xs text-muted-foreground tabular-nums">
              {t("run.progressDetail", { processed, total })}
            </p>
          </div>

          <dl className="grid grid-cols-2 gap-4 rounded-[var(--radius-card)] border border-border bg-card px-4 py-3 sm:grid-cols-4">
            {counters.map((counter) => (
              <div key={counter.key}>
                <dt className="text-xs text-muted-foreground">
                  {counter.label}
                </dt>
                <dd className="text-lg font-semibold tabular-nums text-foreground">
                  {counter.value}
                </dd>
              </div>
            ))}
          </dl>
        </>
      ) : null}
    </div>
  );
}
