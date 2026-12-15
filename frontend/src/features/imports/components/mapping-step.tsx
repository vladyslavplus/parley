"use client";

import { useTranslations } from "next-intl";
import { useId } from "react";

import { Alert } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { SegmentedControl } from "@/components/ui/segmented-control";
import { SimpleSelect } from "@/components/ui/select";
import {
  CONTACT_TARGET_FIELDS,
  customFieldTarget,
  IMPORT_DUPLICATE_MODES,
  ORDER_CONTACT_FIELDS,
  ORDER_TARGET_FIELDS,
} from "@/features/imports/constants";
import type {
  CrmImportColumnMapping,
  CrmImportCustomField,
  CrmImportDuplicateMode,
  CrmImportKind,
} from "@/features/imports/types";

interface MappingStepProps {
  kind: CrmImportKind;
  headers: readonly string[];
  sampleRow: readonly string[] | null;
  customFields: readonly CrmImportCustomField[];
  mapping: CrmImportColumnMapping;
  duplicateMode: CrmImportDuplicateMode;
  onMappingChange: (fieldKey: string, header: string) => void;
  onDuplicateModeChange: (mode: CrmImportDuplicateMode) => void;
}

interface MappingRow {
  key: string;
  label: string;
  required: boolean;
  oneOf: boolean;
}

export function MappingStep({
  kind,
  headers,
  sampleRow,
  customFields,
  mapping,
  duplicateMode,
  onMappingChange,
  onDuplicateModeChange,
}: MappingStepProps) {
  const t = useTranslations("crm.import");
  const idPrefix = useId();

  const baseFields =
    kind === "contacts" ? CONTACT_TARGET_FIELDS : ORDER_TARGET_FIELDS;
  const rows: MappingRow[] = baseFields.map((field) => ({
    key: field.key,
    label: t(`fields.${field.labelKey}`),
    required: Boolean(field.required),
    oneOf:
      kind === "orders" &&
      (ORDER_CONTACT_FIELDS as readonly string[]).includes(field.key),
  }));
  if (kind === "contacts") {
    for (const field of customFields) {
      rows.push({
        key: customFieldTarget(field.key),
        label: field.label,
        required: false,
        oneOf: false,
      });
    }
  }

  const columnOptions = [
    { value: "", label: t("mapping.doNotImport") },
    ...headers.map((header) => ({ value: header, label: header })),
  ];

  const duplicateOptions = IMPORT_DUPLICATE_MODES.map((mode) => ({
    value: mode,
    label: t(`mapping.duplicateMode.${mode}`),
  }));

  function sampleFor(header: string | undefined): string | null {
    if (!header || !sampleRow) return null;
    const index = headers.indexOf(header);
    if (index < 0) return null;
    return sampleRow[index] ?? "";
  }

  return (
    <div className="space-y-4">
      <p className="text-xs leading-relaxed text-muted-foreground">
        {t("mapping.description")}
      </p>

      {kind === "orders" ? (
        <Alert tone="info">{t("mapping.oneOfRequired")}</Alert>
      ) : null}

      <div className="divide-y divide-border rounded-[var(--radius-card)] border border-border bg-card">
        <div className="hidden gap-3 px-4 py-2 text-[11px] font-medium text-muted-foreground sm:grid sm:grid-cols-[minmax(0,14rem)_minmax(0,1fr)_minmax(0,10rem)]">
          <span>{t("mapping.targetColumn")}</span>
          <span>{t("mapping.fileColumn")}</span>
          <span>{t("mapping.sampleColumn")}</span>
        </div>
        {rows.map((row) => {
          const fieldId = `${idPrefix}-${row.key}`;
          const selectedHeader = mapping[row.key];
          const sample = sampleFor(selectedHeader);
          return (
            <div
              key={row.key}
              className="grid gap-2 px-4 py-3 sm:grid-cols-[minmax(0,14rem)_minmax(0,1fr)_minmax(0,10rem)] sm:items-center sm:gap-3"
            >
              <div className="flex flex-wrap items-center gap-1.5">
                <label
                  htmlFor={fieldId}
                  className="text-xs font-medium text-foreground"
                >
                  {row.label}
                </label>
                {row.required ? (
                  <Badge tone="strong" variant="outline">
                    {t("mapping.required")}
                  </Badge>
                ) : null}
                {row.oneOf ? (
                  <Badge tone="info" variant="outline">
                    {t("mapping.oneOf")}
                  </Badge>
                ) : null}
              </div>

              <SimpleSelect
                id={fieldId}
                value={selectedHeader ?? ""}
                ariaLabel={row.label}
                placeholder={t("mapping.doNotImport")}
                onValueChange={(value) => onMappingChange(row.key, value)}
                options={columnOptions}
              />

              <div className="min-w-0">
                {selectedHeader ? (
                  <span
                    className="block truncate font-mono text-[11px] text-muted-foreground"
                    title={sample ?? undefined}
                  >
                    {sample ? sample : t("mapping.noSample")}
                  </span>
                ) : (
                  <span className="text-xs text-muted-foreground">
                    {t("mapping.noSample")}
                  </span>
                )}
              </div>
            </div>
          );
        })}
      </div>

      {kind === "contacts" ? (
        <div className="space-y-2 rounded-[var(--radius-card)] border border-border bg-card p-4">
          <div>
            <p className="text-sm font-medium text-foreground">
              {t("mapping.duplicateLabel")}
            </p>
            <p className="text-xs text-muted-foreground">
              {t("mapping.duplicateHint")}
            </p>
          </div>
          <SegmentedControl
            value={duplicateMode}
            ariaLabel={t("mapping.duplicateLabel")}
            onChange={onDuplicateModeChange}
            options={duplicateOptions}
          />
        </div>
      ) : (
        <p className="text-xs text-muted-foreground">
          {t("mapping.ordersDuplicateHint")}
        </p>
      )}
    </div>
  );
}
