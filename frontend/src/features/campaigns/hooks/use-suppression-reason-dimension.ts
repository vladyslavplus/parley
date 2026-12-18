"use client";

import { Ban } from "lucide-react";
import { useTranslations } from "next-intl";

import type { FilterDimension } from "@/components/filters/types";
import {
  SUPPRESSION_REASON_LIST,
  type SuppressionReason,
} from "@/features/campaigns/types";

// The suppression reason filter for the shared Filters button.
export function useSuppressionReasonDimension(options: {
  value: string;
  onChange: (value: string) => void;
}): FilterDimension {
  const t = useTranslations("campaigns.suppressions.reasons");
  const tList = useTranslations("campaigns.suppressions");
  const tFilters = useTranslations("crm.filters");
  const label = (reason: string) => t(reason as SuppressionReason);

  return {
    key: "reason",
    label: tList("filters.reason"),
    icon: Ban,
    value: options.value,
    onChange: options.onChange,
    searchPlaceholder: tList("filters.reasonSearch"),
    emptyLabel: tList("filters.reasonEmpty"),
    clearSearchLabel: tFilters("clearSearch"),
    useOptions: (query) => ({
      options: SUPPRESSION_REASON_LIST.filter((reason) =>
        label(reason).toLowerCase().includes(query.toLowerCase()),
      ).map((reason) => ({ id: reason, label: label(reason) })),
      isFetching: false,
    }),
    useValueLabel: (value) =>
      SUPPRESSION_REASON_LIST.some((reason) => reason === value)
        ? label(value)
        : null,
  };
}
