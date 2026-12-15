"use client";

import { FileSpreadsheet, Info, Upload } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { useId, useRef, useState, type DragEvent } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { SimpleSelect } from "@/components/ui/select";
import {
  IMPORT_DELIMITERS,
  type ImportDelimiterLabelKey,
} from "@/features/imports/constants";
import type { ParsedCsv } from "@/features/imports/lib/parse-csv";
import type {
  CrmImportDelimiter,
  CrmImportKind,
} from "@/features/imports/types";
import { LIMITS } from "@/constants/limits";

interface UploadStepProps {
  kind: CrmImportKind;
  fileName: string | null;
  fileSizeBytes: number | null;
  parsed: ParsedCsv | null;
  delimiter: CrmImportDelimiter;
  uploadError: string | null;
  onFileSelected: (file: File) => void;
  onDelimiterChange: (delimiter: CrmImportDelimiter) => void;
}

function formatFileSize(bytes: number, locale: string): string {
  const kilobytes = bytes >= 1024;
  return new Intl.NumberFormat(locale, {
    style: "unit",
    unit: kilobytes ? "kilobyte" : "byte",
    unitDisplay: "short",
    maximumFractionDigits: 1,
  }).format(kilobytes ? bytes / 1024 : bytes);
}

export function UploadStep({
  kind,
  fileName,
  fileSizeBytes,
  parsed,
  delimiter,
  uploadError,
  onFileSelected,
  onDelimiterChange,
}: UploadStepProps) {
  const t = useTranslations("crm.import");
  const locale = useLocale();
  const inputRef = useRef<HTMLInputElement>(null);
  const delimiterId = useId();
  const [dragging, setDragging] = useState(false);

  const delimiterLabel: ImportDelimiterLabelKey =
    IMPORT_DELIMITERS.find((entry) => entry.value === delimiter)?.labelKey ??
    "comma";

  function handleDrop(event: DragEvent<HTMLDivElement>) {
    event.preventDefault();
    setDragging(false);
    const file = event.dataTransfer.files?.[0];
    if (file) onFileSelected(file);
  }

  return (
    <div className="space-y-4">
      {kind === "orders" ? (
        <Alert tone="info">
          <span className="flex items-start gap-2">
            <Info className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
            <span>{t("upload.ordersContactHint")}</span>
          </span>
        </Alert>
      ) : null}

      <div
        onDragEnter={(event) => {
          event.preventDefault();
          setDragging(true);
        }}
        onDragOver={(event) => {
          event.preventDefault();
          setDragging(true);
        }}
        onDragLeave={(event) => {
          event.preventDefault();
          setDragging(false);
        }}
        onDrop={handleDrop}
        className={
          dragging
            ? "flex flex-col items-center justify-center gap-2 rounded-[var(--radius-card)] border border-dashed border-info bg-info/10 px-6 py-8 text-center transition-colors"
            : "flex flex-col items-center justify-center gap-2 rounded-[var(--radius-card)] border border-dashed border-border bg-card/40 px-6 py-8 text-center transition-colors"
        }
      >
        <Upload className="h-7 w-7 text-muted-foreground" aria-hidden="true" />
        <div className="space-y-1">
          <p className="text-sm font-medium text-foreground">
            {t("upload.dropzoneTitle")}
          </p>
          <p className="text-xs text-muted-foreground">
            {t("upload.dropzoneHint")}
          </p>
        </div>
        <input
          ref={inputRef}
          type="file"
          accept=".csv,text/csv"
          aria-label={t("upload.fileInput")}
          className="sr-only"
          onChange={(event) => {
            const file = event.target.files?.[0];
            if (file) onFileSelected(file);
            event.target.value = "";
          }}
        />
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          onClick={() => inputRef.current?.click()}
        >
          <Upload className="h-3.5 w-3.5" aria-hidden="true" />
          <span>{t("upload.chooseFile")}</span>
        </Button>
        <p className="text-[11px] text-muted-foreground">
          {t("upload.acceptHint", {
            maxMb: LIMITS.importMaxCsvBytes / (1024 * 1024),
          })}
        </p>
      </div>

      {uploadError ? <Alert tone="error">{uploadError}</Alert> : null}

      <div className="max-w-sm space-y-1.5">
        <label
          htmlFor={delimiterId}
          className="text-xs font-medium text-foreground"
        >
          {t("upload.delimiterLabel")}
        </label>
        <SimpleSelect
          id={delimiterId}
          value={delimiter}
          disabled={!parsed}
          ariaLabel={t("upload.delimiterLabel")}
          onValueChange={(value) =>
            onDelimiterChange(value as CrmImportDelimiter)
          }
          options={IMPORT_DELIMITERS.map((entry) => ({
            value: entry.value,
            label: t(`delimiter.${entry.labelKey}`),
          }))}
        />
        <p className="text-xs text-muted-foreground">
          {t("upload.delimiterHint")}
        </p>
      </div>

      {parsed && fileName ? (
        <div className="space-y-3 rounded-[var(--radius-card)] border border-border bg-card p-4">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex min-w-0 items-center gap-2">
              <FileSpreadsheet
                className="h-4 w-4 shrink-0 text-muted-foreground"
                aria-hidden="true"
              />
              <span className="truncate text-sm font-medium text-foreground">
                {fileName}
              </span>
            </div>
            <span className="text-xs text-muted-foreground tabular-nums">
              {formatFileSize(fileSizeBytes ?? parsed.byteSize, locale)}
            </span>
          </div>

          <dl className="grid grid-cols-1 gap-3 text-xs sm:grid-cols-3">
            <div>
              <dt className="text-muted-foreground">
                {t("upload.columnsLabel")}
              </dt>
              <dd className="font-medium tabular-nums text-foreground">
                {parsed.headers.length}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">{t("upload.rowsLabel")}</dt>
              <dd className="font-medium tabular-nums text-foreground">
                {parsed.rowCount}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">
                {t("upload.delimiterSummaryLabel")}
              </dt>
              <dd className="font-medium text-foreground">
                {t(`delimiter.${delimiterLabel}`)}
              </dd>
            </div>
          </dl>

          <div className="space-y-1.5">
            <p className="text-xs text-muted-foreground">
              {t("upload.detectedColumns")}
            </p>
            <div className="flex flex-wrap gap-1.5">
              {parsed.headers.map((header, index) => (
                <span
                  key={`${header}-${index}`}
                  className="rounded border border-border bg-muted/50 px-1.5 py-0.5 font-mono text-[11px] text-muted-foreground"
                >
                  {header}
                </span>
              ))}
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
