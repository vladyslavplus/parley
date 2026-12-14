"use client";

import { RefreshCw } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { RowErrorList } from "@/features/imports/components/row-error-list";
import type {
  CrmImportAction,
  CrmImportPreview,
} from "@/features/imports/types";

interface PreviewStepProps {
  preview: CrmImportPreview | null;
  pending: boolean;
  errorMessage: string | null;
  onRetry: () => void;
}

const ACTION_CLASSES: Record<CrmImportAction, string> = {
  create: "border-success/40 bg-success/10 text-success",
  update: "border-info/40 bg-info/10 text-info",
  skip: "border-border bg-muted text-muted-foreground",
  error: "border-destructive/40 bg-destructive/10 text-destructive",
};

export function PreviewStep({
  preview,
  pending,
  errorMessage,
  onRetry,
}: PreviewStepProps) {
  const t = useTranslations("crm.import");
  const format = useFormatter();

  const showSkeleton = pending || (!preview && !errorMessage);

  if (showSkeleton) {
    return (
      <div className="space-y-4" aria-busy="true">
        <p className="text-xs text-muted-foreground">{t("preview.loading")}</p>
        <div className="grid grid-cols-2 gap-4 rounded-[var(--radius-card)] border border-border bg-card px-4 py-3 sm:grid-cols-5">
          {Array.from({ length: 5 }).map((_, index) => (
            <div key={index} className="space-y-2">
              <Skeleton className="h-3 w-16 motion-reduce:animate-none" />
              <Skeleton className="h-5 w-10 motion-reduce:animate-none" />
            </div>
          ))}
        </div>
        <div className="overflow-hidden rounded-[var(--radius-card)] border border-border bg-card">
          <div className="space-y-2 border-b border-border bg-muted/50 px-3 py-2">
            <Skeleton className="h-3 w-40 motion-reduce:animate-none" />
          </div>
          <div className="space-y-2 px-3 py-3">
            {Array.from({ length: 4 }).map((_, index) => (
              <Skeleton
                key={index}
                className="h-6 w-full motion-reduce:animate-none"
              />
            ))}
          </div>
        </div>
      </div>
    );
  }

  if (!preview) {
    return (
      <Alert tone="error">
        <span className="flex flex-wrap items-center gap-3">
          <span>{errorMessage ?? t("preview.cannotRun")}</span>
          <Button
            type="button"
            variant="secondary"
            className="gap-1.5 px-3 text-xs"
            onClick={onRetry}
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
            <span>{t("preview.retry")}</span>
          </Button>
        </span>
      </Alert>
    );
  }

  const counters = [
    {
      key: "total",
      label: t("preview.counters.total"),
      value: preview.totalRows,
    },
    {
      key: "create",
      label: t("preview.counters.create"),
      value: preview.createRows,
    },
    {
      key: "update",
      label: t("preview.counters.update"),
      value: preview.updateRows,
    },
    {
      key: "duplicate",
      label: t("preview.counters.duplicate"),
      value: preview.duplicateRows,
    },
    {
      key: "invalid",
      label: t("preview.counters.invalid"),
      value: preview.invalidRows,
    },
  ];

  return (
    <div className="space-y-5">
      <dl className="grid grid-cols-2 gap-4 rounded-[var(--radius-card)] border border-border bg-card px-4 py-3 sm:grid-cols-5">
        {counters.map((counter) => (
          <div key={counter.key}>
            <dt className="text-xs text-muted-foreground">{counter.label}</dt>
            <dd className="text-lg font-semibold tabular-nums text-foreground">
              {format.number(Number(counter.value))}
            </dd>
          </div>
        ))}
      </dl>

      {Number(preview.validRows) === 0 ? (
        <Alert tone="warning">{t("preview.cannotRun")}</Alert>
      ) : null}

      <section className="space-y-2">
        <h2 className="text-sm font-semibold text-foreground">
          {t("preview.sampleTitle")}
        </h2>
        {preview.sampleRows.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {t("preview.sampleEmpty")}
          </p>
        ) : (
          <div className="overflow-x-auto rounded-[var(--radius-card)] border border-border bg-card">
            <table className="w-full text-left text-xs">
              <thead className="bg-muted/50 text-muted-foreground">
                <tr>
                  <th scope="col" className="px-3 py-2 font-medium">
                    {t("preview.columns.row")}
                  </th>
                  <th scope="col" className="px-3 py-2 font-medium">
                    {t("preview.columns.identifier")}
                  </th>
                  <th scope="col" className="px-3 py-2 font-medium">
                    {t("preview.columns.action")}
                  </th>
                  <th scope="col" className="px-3 py-2 font-medium">
                    {t("preview.columns.summary")}
                  </th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {preview.sampleRows.map((row, index) => (
                  <tr key={`${row.rowNumber}-${row.identifier}-${index}`}>
                    <td className="px-3 py-2 tabular-nums text-muted-foreground whitespace-nowrap">
                      {row.rowNumber}
                    </td>
                    <td className="px-3 py-2 font-mono text-[11px] text-foreground">
                      {row.identifier}
                    </td>
                    <td className="px-3 py-2">
                      <span
                        className={`inline-flex items-center rounded-[var(--radius-control)] border px-2 py-0.5 text-[11px] font-medium leading-5 whitespace-nowrap ${ACTION_CLASSES[row.action]}`}
                      >
                        {t(`preview.actions.${row.action}`)}
                      </span>
                    </td>
                    <td className="px-3 py-2 text-muted-foreground">
                      {row.summary}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="space-y-2">
        <h2 className="text-sm font-semibold text-foreground">
          {t("preview.errorsTitle")}
        </h2>
        {preview.errors.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {t("preview.noErrors")}
          </p>
        ) : (
          <RowErrorList
            errors={preview.errors}
            notice={
              preview.hasMoreErrors
                ? t("preview.moreErrors", { count: preview.errors.length })
                : null
            }
          />
        )}
      </section>
    </div>
  );
}
