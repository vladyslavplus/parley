"use client";

import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import {
  newestModelOf,
  scoringRunPollInterval,
} from "@/features/insights/lib/scoring";
import type {
  ContactScores,
  PriorityPage,
  ScoringModel,
  ScoringRun,
  ScoringStatus,
} from "@/features/insights/types";
import { BACKEND_PATHS } from "@/constants/routes";
import { backendJson } from "@/lib/api/bff-client";

// Contact scores for the record panel. Values come back only for viewers with
// `insights.ml.view`; the panel handles that.
export function useContactScores(contactId: string, enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.contactScores(contactId),
    queryFn: () =>
      backendJson<ContactScores>(
        BACKEND_PATHS.contactScores,
        {
          locale,
        },
        { contactId },
      ),
    enabled,
  });
}

export function useScoringModels(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsModels(),
    queryFn: () =>
      backendJson<ScoringModel[]>(BACKEND_PATHS.insightsModels, { locale }),
    enabled,
  });
}

// The ML status of the priority list, read from its first row. The list also
// says whether it is ranked by ML or RFM; the status explains why.
export function useMlStatus(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsMlStatus(),
    queryFn: () =>
      backendJson<PriorityPage>(BACKEND_PATHS.insightsPriority, {
        locale,
        query: { limit: 1 },
      }),
    enabled,
  });
}

// Operational freshness of both scoring kinds and the schedule settings.
export function useScoringStatus(enabled = true) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsScoringStatus(),
    queryFn: () =>
      backendJson<ScoringStatus>(BACKEND_PATHS.insightsScoringStatus, {
        locale,
      }),
    enabled,
    placeholderData: keepPreviousData,
  });
}

export function useScoringRun(runId: string | null) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.insightsScoringRun(runId ?? ""),
    queryFn: () =>
      backendJson<ScoringRun>(
        BACKEND_PATHS.insightsScoringRun,
        { locale },
        { scoringRunId: runId ?? "" },
      ),
    enabled: runId !== null,
    // Poll until the run is finished; the interval comes from the shared limits.
    refetchInterval: (query) =>
      scoringRunPollInterval(query.state.data?.status),
  });
}

// Starts a run. The run's progress is read by `useScoringRun`; when it finishes,
// the ranking and the scores it changed are refreshed.
export function useStartScoringRun() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (kind: "uplift" | "clv") =>
      backendJson<ScoringRun>(BACKEND_PATHS.insightsScoringRuns, {
        method: "POST",
        body: { kind },
        locale,
      }),
    onSuccess: (run) => {
      queryClient.setQueryData(queryKeys.insightsScoringRun(run.id), run);
    },
  });
}

// Whether top-uplift targeting can run: the priority list reports `ready` only when
// ML is on, a model is active and a completed uplift run exists. The model shown
// next to the option is the one the scores come from.
export function useUpliftReadiness(enabled: boolean) {
  const status = useMlStatus(enabled);
  const models = useScoringModels(enabled);
  return {
    ready: status.data?.mlStatus === "ready",
    model: newestModelOf(models.data ?? [], "uplift"),
    isPending: status.isPending || models.isPending,
  };
}

// Re-reads the model registry from the service. Admins only; the server checks the
// permission. Returns how many models the sync found available.
export function useSyncScoringModels() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () =>
      backendJson<{ synced: number | string }>(
        BACKEND_PATHS.insightsModelsSync,
        {
          method: "POST",
          body: {},
          locale,
        },
      ),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: queryKeys.insightsModels() }),
  });
}
