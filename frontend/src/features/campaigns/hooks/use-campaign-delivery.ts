"use client";

import {
  keepPreviousData,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";
import { useEffect, useState } from "react";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import { HEADERS } from "@/constants/session";
import { shouldPollProgress } from "@/features/campaigns/progress/progress-state";
import type {
  Campaign,
  CampaignProgress,
  CampaignResultCharts,
  CampaignResults,
} from "@/features/campaigns/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";
import { BACKEND_PATHS } from "@/constants/routes";

// Delivery counts. They are polled only while the campaign is sending; one
// more read happens when its status changes, so the final numbers show.
export function useCampaignProgress(id: string, status: string) {
  const locale = useLocale();
  return useQuery({
    queryKey: [...queryKeys.campaignProgress(id), status],
    queryFn: () =>
      backendJson<CampaignProgress>(
        BACKEND_PATHS.campaignProgress,
        { locale },
        { id },
      ),
    staleTime: 0,
    refetchInterval: shouldPollProgress(status)
      ? LIMITS.campaignProgressPollMs
      : false,
  });
}

export function useCampaignResults(id: string, enabled: boolean) {
  const locale = useLocale();
  // Set while a refresh is queued: the figure `computedAt` it must move past.
  const [waiting, setWaiting] = useState<{ before: string | null } | null>(
    null,
  );
  const queryClient = useQueryClient();

  const query = useQuery({
    queryKey: queryKeys.campaignResults(id),
    queryFn: () =>
      backendJson<CampaignResults>(
        BACKEND_PATHS.campaignResults,
        { locale },
        { id },
      ),
    enabled,
    staleTime: 0,
    // After a refresh request the figures are polled until the job has
    // recomputed them (or the wait is given up in `refresh`).
    refetchInterval: (state) =>
      waiting !== null && state.state.data?.computedAt === waiting.before
        ? LIMITS.resultsRefreshPollMs
        : false,
  });

  async function refresh() {
    const before = query.data?.computedAt ?? null;
    await backendVoid(
      BACKEND_PATHS.campaignResultsRefresh,
      { method: "POST", locale },
      { id },
    );
    setWaiting({ before });
    setTimeout(() => setWaiting(null), LIMITS.resultsRefreshMaxMs);
    await Promise.all([
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignResults(id),
      }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignResultCharts(id),
      }),
    ]);
  }

  const computedAt = query.data?.computedAt ?? null;

  // Once a refresh has moved `computedAt`, the charts read the same recomputed
  // figures and are refreshed with them.
  useEffect(() => {
    if (waiting === null || computedAt === waiting.before) return;
    void queryClient.invalidateQueries({
      queryKey: queryKeys.campaignResultCharts(id),
    });
  }, [computedAt, id, queryClient, waiting]);

  const refreshing = waiting !== null && computedAt === waiting.before;

  return { ...query, refresh, refreshing };
}

export function useCampaignResultCharts(campaignId: string, enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.campaignResultCharts(campaignId),
    queryFn: () =>
      backendJson<CampaignResultCharts>(
        BACKEND_PATHS.campaignResultCharts,
        { locale },
        { id: campaignId },
      ),
    enabled,
    staleTime: 0,
    placeholderData: keepPreviousData,
  });
}

// Actions of the send step. Starting takes the Idempotency-Key of the current
// confirmation so a retry cannot start the campaign twice.
export function useCampaignSending(id: string) {
  const locale = useLocale();
  const queryClient = useQueryClient();

  async function start(idempotencyKey: string): Promise<Campaign> {
    const started = await backendJson<Campaign>(
      BACKEND_PATHS.campaignStart,
      {
        method: "POST",
        locale,
        headers: { [HEADERS.idempotencyKey]: idempotencyKey },
      },
      { id },
    );
    queryClient.setQueryData(queryKeys.campaign(id), started);
    await queryClient.invalidateQueries({
      queryKey: queryKeys.campaignProgress(id),
    });
    return started;
  }

  function sendTest(): Promise<void> {
    return backendVoid(
      BACKEND_PATHS.campaignTestSend,
      { method: "POST", locale },
      { id },
    );
  }

  return { start, sendTest };
}
