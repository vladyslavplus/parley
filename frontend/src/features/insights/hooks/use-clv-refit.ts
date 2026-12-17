"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import { scoringRunPollInterval } from "@/features/insights/lib/scoring";
import type {
  ClvRefitReadinessView,
  ClvRefitRunView,
} from "@/features/insights/types";
import { backendJson } from "@/lib/api/bff-client";

// Whether the organization can refit its CLV model, with the customer counts
// against the configured thresholds and the active and latest runs.
export function useClvRefitReadiness(enabled = true) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsClvRefitReadiness(),
    queryFn: () =>
      backendJson<ClvRefitReadinessView>(
        BACKEND_PATHS.insightsClvRefitReadiness,
        { locale },
      ),
    enabled,
  });
}

// One CLV refit run. Polled until it finishes, then left alone.
export function useClvRefitRun(runId: string | null) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsClvRefitRun(runId ?? ""),
    queryFn: () =>
      backendJson<ClvRefitRunView>(
        BACKEND_PATHS.insightsClvRefitRun,
        { locale },
        { runId: runId ?? "" },
      ),
    enabled: runId !== null,
    refetchInterval: (query) =>
      scoringRunPollInterval(query.state.data?.status),
  });
}

// Starts a per-organization CLV refit. The run's progress is followed by
// `useClvRefitRun`; the readiness endpoint is refreshed so an active run is
// reported consistently.
export function useStartClvRefit() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () =>
      backendJson<ClvRefitRunView>(BACKEND_PATHS.insightsClvRefitRuns, {
        method: "POST",
        locale,
      }),
    onSuccess: (run) => {
      queryClient.setQueryData(queryKeys.insightsClvRefitRun(run.id), run);
      return queryClient.invalidateQueries({
        queryKey: queryKeys.insightsClvRefitReadiness(),
      });
    },
  });
}
