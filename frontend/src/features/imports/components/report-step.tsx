"use client";

import { CheckCircle2, Download, RefreshCw } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";

import { Alert } from "@/components/ui/alert";
import { Button, buttonVariants } from "@/components/ui/button";
import {
  contactImportErrorsRoute,
  orderImportErrorsRoute,
  ROUTES,
} from "@/constants/routes";
import { RowErrorList } from "@/features/imports/components/row-error-list";
import type {
  CrmImportJob,
  CrmImportKind,
  CrmImportPreviewError,
} from "@/features/imports/types";
import { Link } from "@/i18n/navigation";

interface ReportStepProps {
  kind: CrmImportKind;
  job: CrmImportJob | null;
  errors: readonly CrmImportPreviewError[];
  onReset: () => void;
}

const ERROR_PREVIEW_LIMIT = 5;

export function ReportStep({ kind, job, errors, onReset }: ReportStepProps) {
  const t = useTranslations("crm.import");
  const format = useFormatter();

  const created = Number(job?.createdRows ?? 0);
  const updated = Number(job?.updatedRows ?? 0);
  const skipped = Number(job?.skippedRows ?? 0);
  const failed = Number(job?.failedRows ?? 0);
  const errorDownloadUrl =
    job && job.hasErrorReport
      ? kind === "contacts"
        ? contactImportErrorsRoute(job.id)
        : orderImportErrorsRoute(job.id)
      : null;
  const destination = kind === "contacts" ? ROUTES.contacts : ROUTES.orders;
  const destinationLabel =
    kind === "contacts" ? t("report.backToContacts") : t("report.backToOrders");

  const counters = [
    { key: "created", label: t("report.counters.created"), value: created },
    { key: "updated", label: t("report.counters.updated"), value: updated },
    { key: "skipped", label: t("report.counters.skipped"), value: skipped },
    { key: "failed", label: t("report.counters.failed"), value: failed },
  ];

  return (
    <div className="space-y-5">
      <div className="flex items-center gap-2">
        <CheckCircle2 className="h-5 w-5 text-success" aria-hidden="true" />
        <h2 className="text-base font-semibold text-foreground">
          {t("report.title")}
        </h2>
      </div>

      <dl className="grid grid-cols-2 gap-4 rounded-[var(--radius-card)] border border-border bg-card px-4 py-3 sm:grid-cols-4">
        {counters.map((counter) => (
          <div key={counter.key}>
            <dt className="text-xs text-muted-foreground">{counter.label}</dt>
            <dd className="text-lg font-semibold tabular-nums text-foreground">
              {format.number(counter.value)}
            </dd>
          </div>
        ))}
      </dl>

      <section className="space-y-3 rounded-[var(--radius-card)] border border-border bg-card p-4">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="space-y-0.5">
            <h3 className="text-sm font-semibold text-foreground">
              {t("report.errorSectionTitle")}
            </h3>
            {failed > 0 ? (
              <p className="text-xs text-muted-foreground">
                {t("report.downloadHint")}
              </p>
            ) : null}
          </div>
          {errorDownloadUrl ? (
            <a
              href={errorDownloadUrl}
              download
              className={buttonVariants({
                variant: "primary",
                className: "gap-1.5 px-3 text-xs",
              })}
            >
              <Download className="h-3.5 w-3.5" aria-hidden="true" />
              <span>{t("report.downloadErrors")}</span>
            </a>
          ) : null}
        </div>

        {failed === 0 ? (
          <Alert tone="success">{t("report.noErrors")}</Alert>
        ) : null}

        {failed > 0 && errors.length > 0 ? (
          <div className="space-y-2">
            <p className="text-xs font-medium text-foreground">
              {t("report.errorPreviewTitle")}
            </p>
            <RowErrorList errors={errors.slice(0, ERROR_PREVIEW_LIMIT)} />
          </div>
        ) : null}
      </section>

      <div className="flex flex-wrap items-center gap-2">
        <Link
          href={destination}
          className={buttonVariants({
            variant: "primary",
            className: "gap-1.5 px-3 text-xs",
          })}
        >
          {destinationLabel}
        </Link>
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          onClick={onReset}
        >
          <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
          <span>{t("report.importAnother")}</span>
        </Button>
      </div>
    </div>
  );
}
