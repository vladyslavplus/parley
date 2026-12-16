"use client";

import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import {
  priorityQuery,
  type PriorityFilterValues,
  type PriorityPaging,
} from "@/features/insights/lib/priority-query";
import type {
  DashboardOverview,
  MlSettings,
  PriorityPage,
  PrioritySegmentCounts,
} from "@/features/insights/types";
import { BACKEND_PATHS } from "@/constants/routes";
import { backendJson } from "@/lib/api/bff-client";

// One keyset page of the priority list. The previous page stays on screen while
// the segment or the page changes.
export function usePriority(
  values: PriorityFilterValues,
  paging: PriorityPaging,
  enabled: boolean,
) {
  const locale = useLocale();
  const query = priorityQuery(values, paging);
  return useQuery({
    queryKey: queryKeys.insightsPriority(query),
    queryFn: () =>
      backendJson<PriorityPage>(BACKEND_PATHS.insightsPriority, {
        locale,
        query,
      }),
    enabled,
    placeholderData: keepPreviousData,
  });
}

// Both segment taxonomies around the latest priority day: how many contacts of
// each segment are on the list and how many exist in the caller's scope. Every
// segment comes back, including the empty ones, so a filter can say "0 з 827".
export function usePrioritySegments(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsPrioritySegments(),
    queryFn: () =>
      backendJson<PrioritySegmentCounts>(
        BACKEND_PATHS.insightsPrioritySegments,
        {
          locale,
        },
      ),
    enabled,
    staleTime: LIMITS.queryStaleTimeMs,
  });
}

// Totals only. The server caches it for a short time; the client keeps it fresh
// for the same window.
export function useDashboardOverview(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.dashboardOverview(),
    queryFn: () =>
      backendJson<DashboardOverview>(BACKEND_PATHS.dashboardsOverview, {
        locale,
      }),
    enabled,
    staleTime: LIMITS.queryStaleTimeMs,
  });
}

export function useMlSettings(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsMlSettings(),
    queryFn: () =>
      backendJson<MlSettings>(BACKEND_PATHS.insightsMlSettings, { locale }),
    enabled,
  });
}

export interface SaveMlSettingsInput {
  mlEnabled: boolean;
  version: number;
  // Omitted keeps the stored choice; null follows the service default.
  activeUpliftVersion?: string | null;
  activeClvVersion?: string | null;
  // Omitted keeps the stored cost.
  contactCost?: number;
  // Omitted keeps the stored fallback; null clears it.
  defaultConversionValue?: number | null;
}

// Saves the switch with the version the admin read. A 409 is handled by the
// caller; a successful save replaces the cached settings and refreshes the
// registry, scoring status and priority list.
export function useSaveMlSettings() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: SaveMlSettingsInput) =>
      backendJson<MlSettings>(BACKEND_PATHS.insightsMlSettings, {
        method: "PUT",
        body: input,
        locale,
      }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(queryKeys.insightsMlSettings(), saved);
      // The model in use changes which registry row is marked active, the
      // freshness status depends on the switch and active versions, and the
      // priority list is rebuilt from the new model and economics.
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.insightsMlSettings(),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.insightsModels() }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.insightsScoringStatus(),
        }),
        queryClient.invalidateQueries({
          queryKey: [...queryKeys.all, "insights", "priority"],
        }),
      ]);
    },
  });
}
