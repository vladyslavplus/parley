"use client";

import { useTranslations } from "next-intl";

import type { CrmImportPreviewError } from "@/features/imports/types";

interface RowErrorListProps {
  errors: readonly CrmImportPreviewError[];
  notice?: string | null;
}

export function RowErrorList({ errors, notice }: RowErrorListProps) {
  const t = useTranslations("crm.import");

  if (errors.length === 0) return null;

  return (
    <div className="space-y-2">
      <div className="overflow-x-auto rounded-[var(--radius-card)] border border-border bg-card">
        <table className="w-full text-left text-xs">
          <thead className="bg-muted/50 text-muted-foreground">
            <tr>
              <th scope="col" className="px-3 py-2 font-medium">
                {t("preview.columns.row")}
              </th>
              <th scope="col" className="px-3 py-2 font-medium">
                {t("preview.columns.field")}
              </th>
              <th scope="col" className="px-3 py-2 font-medium">
                {t("preview.columns.message")}
              </th>
              <th scope="col" className="px-3 py-2 font-medium">
                {t("preview.columns.rawIdentifier")}
              </th>
            </tr>
          </thead>
          <tbody className="divide-y divide-border">
            {errors.map((error, index) => (
              <tr
                key={`${error.rowNumber}-${error.field}-${index}`}
                className="align-top"
              >
                <td className="px-3 py-2 font-medium tabular-nums text-foreground whitespace-nowrap">
                  {error.rowNumber}
                </td>
                <td className="px-3 py-2 font-mono text-[11px] text-muted-foreground whitespace-nowrap">
                  {error.field}
                </td>
                <td className="px-3 py-2 text-foreground">{error.message}</td>
                <td className="px-3 py-2 font-mono text-[11px] text-muted-foreground">
                  {error.rawIdentifier}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {notice ? (
        <p className="text-xs text-muted-foreground">{notice}</p>
      ) : null}
    </div>
  );
}
