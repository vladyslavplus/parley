"use client";

import { Building2 } from "lucide-react";
import { useTranslations } from "next-intl";

import { LIMITS } from "@/constants/limits";
import {
  SearchablePicker,
  type PickerOptions,
  type PickerOptionsArgs,
} from "@/features/crm/components/crm-searchable-picker";
import { useCompanies } from "@/features/crm/hooks/use-companies";
import type { Company } from "@/features/crm/types";

interface Props {
  value?: string | null;
  valueName?: string | null;
  onChange: (companyId: string | null, companyName?: string | null) => void;
  disabled?: boolean;
  placeholder?: string;
  variant?: "inline" | "control";
  className?: string;
  ariaLabel?: string;
}

function useCompanyPickerOptions({
  query,
  open,
  value,
}: PickerOptionsArgs<Company, null>): PickerOptions<Company> {
  const companiesQuery = useCompanies(
    {
      q: query || undefined,
      limit: LIMITS.companyPickerLimit,
    },
    { enabled: open },
  );

  const companies = companiesQuery.data?.items ?? [];

  return {
    items: companies,
    isFetching: companiesQuery.isFetching,
    selected: value ? (companies.find((c) => c.id === value) ?? null) : null,
  };
}

export function CompanyPicker({
  value,
  valueName,
  onChange,
  disabled = false,
  placeholder,
  variant = "control",
  className,
  ariaLabel,
}: Props) {
  const t = useTranslations("crm.companies");

  const triggerPlaceholder = placeholder ?? t("picker.noCompany");
  const triggerLabel = ariaLabel ?? placeholder ?? t("picker.placeholder");

  return (
    <SearchablePicker<Company, null>
      value={value}
      onChange={(id, company) => onChange(id, company?.name ?? null)}
      useOptions={useCompanyPickerOptions}
      context={null}
      renderValue={(selected) =>
        valueName || (value ? selected?.name : null) || null
      }
      renderOption={(company) => (
        <div className="flex items-center gap-2 truncate">
          <Building2 className="h-3.5 w-3.5 text-muted-foreground shrink-0" />
          <div className="flex flex-col truncate">
            <span className="truncate font-medium">{company.name}</span>
            {company.domain && (
              <span className="text-[10px] text-muted-foreground truncate">
                {company.domain}
              </span>
            )}
          </div>
        </div>
      )}
      clearOption={<span className="italic">{t("picker.noCompany")}</span>}
      emptyPolicy="withQuery"
      labels={{
        searchPlaceholder: t("picker.searchPlaceholder"),
        clearSearch: t("picker.clear"),
        listLabel: t("picker.title"),
        loading: t("picker.loading"),
        empty: t("picker.empty"),
        resultsCount: (count) => t("picker.resultsCount", { count }),
      }}
      placeholder={triggerPlaceholder}
      ariaLabel={triggerLabel}
      icon={variant === "control" ? Building2 : undefined}
      variant={variant}
      inlineValueClassName="text-info hover:underline"
      disabled={disabled}
      className={className}
      contentClassName="min-w-[200px]"
      listClassName="max-h-56"
    />
  );
}
