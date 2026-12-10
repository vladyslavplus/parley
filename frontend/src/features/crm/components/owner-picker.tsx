"use client";

import { User } from "lucide-react";
import { useTranslations } from "next-intl";

import { LIMITS } from "@/constants/limits";
import {
  SearchablePicker,
  type PickerOptions,
  type PickerOptionsArgs,
} from "@/features/crm/components/crm-searchable-picker";
import { useOwners, type OwnerOption } from "@/features/crm/hooks/use-owners";

export interface OwnerPickerProps {
  value?: string | null;
  valueDisplayName?: string | null;
  valueEmail?: string | null;
  onChange: (ownerId: string | null, owner?: OwnerOption | null) => void;
  allowClear?: boolean;
  clearLabel?: string;
  disabled?: boolean;
  placeholder?: string;
  variant?: "control" | "inline";
  className?: string;
  ariaLabel?: string;
}

interface OwnerPickerContext {
  valueDisplayName: string | null | undefined;
  valueEmail: string | null | undefined;
}

// The selected owner can sit outside the current search page, so it is
// resolved from a wider lookup unless the caller already gave a name or email.
function useOwnerPickerOptions({
  query,
  open,
  value,
  known,
  context,
}: PickerOptionsArgs<
  OwnerOption,
  OwnerPickerContext
>): PickerOptions<OwnerOption> {
  const ownersQuery = useOwners(
    {
      q: query || undefined,
      limit: LIMITS.ownerPickerLimit,
    },
    { enabled: open || Boolean(value) },
  );

  const owners = ownersQuery.data?.items ?? [];
  const matchedInPrimary = value ? owners.find((o) => o.id === value) : null;

  const lookupOwnersQuery = useOwners(
    {
      limit: LIMITS.ownerPickerMaxLimit,
    },
    {
      enabled:
        Boolean(value) &&
        !matchedInPrimary &&
        known?.id !== value &&
        !context.valueDisplayName &&
        !context.valueEmail,
    },
  );
  const lookupOwners = lookupOwnersQuery.data?.items ?? [];
  const matchedInLookup = value
    ? lookupOwners.find((o) => o.id === value)
    : null;

  const discovered = matchedInPrimary ?? matchedInLookup ?? null;
  const rememberedMatch = value && known?.id === value ? known : null;

  return {
    items: owners,
    isFetching: ownersQuery.isFetching,
    selected: discovered ?? rememberedMatch,
  };
}

export function OwnerPicker({
  value,
  valueDisplayName,
  valueEmail,
  onChange,
  allowClear = true,
  clearLabel,
  disabled = false,
  placeholder,
  variant = "control",
  className,
  ariaLabel,
}: OwnerPickerProps) {
  const tFilters = useTranslations("crm.filters");

  const resolvedClearLabel = clearLabel ?? tFilters("allOwners");
  const triggerPlaceholder = placeholder ?? resolvedClearLabel;
  const triggerLabel = ariaLabel ?? tFilters("owner");

  return (
    <SearchablePicker<OwnerOption, OwnerPickerContext>
      value={value}
      onChange={onChange}
      useOptions={useOwnerPickerOptions}
      context={{ valueDisplayName, valueEmail }}
      renderValue={(selected) => {
        const resolvedName =
          selected?.displayName ??
          valueDisplayName ??
          selected?.email ??
          valueEmail ??
          null;
        const resolvedEmail = selected?.email ?? valueEmail ?? null;
        const label =
          resolvedName ??
          (value ? tFilters("ownerPicker.selectedFallback") : null);

        if (!label) return null;
        if (variant === "inline") return label;
        if (!value) return null;

        return (
          <span>
            <span className="font-medium text-foreground">{label}</span>
            {resolvedEmail && resolvedEmail !== label && (
              <span className="text-muted-foreground ml-1">
                ({resolvedEmail})
              </span>
            )}
          </span>
        );
      }}
      renderOption={(owner) => {
        const primaryLabel = owner.displayName || owner.email || owner.id;
        const secondaryEmail =
          owner.displayName && owner.email ? owner.email : null;

        return (
          <div className="flex items-center gap-2 min-w-0">
            <User className="h-3.5 w-3.5 text-muted-foreground shrink-0" />
            <div className="flex flex-col min-w-0">
              <span className="truncate font-medium">{primaryLabel}</span>
              {secondaryEmail && (
                <span className="font-mono text-[10px] text-muted-foreground truncate">
                  {secondaryEmail}
                </span>
              )}
            </div>
          </div>
        );
      }}
      clearOption={allowClear ? <span>{resolvedClearLabel}</span> : undefined}
      emptyPolicy="always"
      labels={{
        searchPlaceholder: tFilters("ownerPicker.searchPlaceholder"),
        clearSearch: tFilters("clearSearch"),
        listLabel: tFilters("owner"),
        loading: tFilters("ownerPicker.loading"),
        empty: tFilters("ownerPicker.empty"),
        resultsCount: (count) =>
          tFilters("ownerPicker.resultsCount", { count }),
      }}
      placeholder={triggerPlaceholder}
      ariaLabel={triggerLabel}
      icon={variant === "control" ? User : undefined}
      variant={variant}
      disabled={disabled}
      className={className}
      contentClassName="min-w-[240px]"
      listClassName="max-h-44"
    />
  );
}
