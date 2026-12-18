"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import { HEADERS } from "@/constants/session";
import type { Campaign } from "@/features/campaigns/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";

// Lifecycle and schedule writes of one campaign. Each successful write stores
// the returned campaign and refreshes every view that shows its state.
export function useCampaignLifecycle() {
  const locale = useLocale();
  const queryClient = useQueryClient();

  async function refreshCampaign(id: string) {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.campaignsAll() }),
      queryClient.invalidateQueries({ queryKey: queryKeys.campaign(id) }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignProgress(id),
      }),
      queryClient.invalidateQueries({ queryKey: queryKeys.campaignReview(id) }),
    ]);
  }

  async function lifecycleAction(
    pathKey: "campaignCancel" | "campaignPause" | "campaignResume",
    id: string,
    idempotencyKey: string,
  ): Promise<Campaign> {
    const updated = await backendJson<Campaign>(
      BACKEND_PATHS[pathKey],
      {
        method: "POST",
        locale,
        headers: { [HEADERS.idempotencyKey]: idempotencyKey },
      },
      { id },
    );
    queryClient.setQueryData(queryKeys.campaign(id), updated);
    await refreshCampaign(id);
    return updated;
  }

  function cancel(id: string, idempotencyKey: string): Promise<Campaign> {
    return lifecycleAction("campaignCancel", id, idempotencyKey);
  }

  function pause(id: string, idempotencyKey: string): Promise<Campaign> {
    return lifecycleAction("campaignPause", id, idempotencyKey);
  }

  function resume(id: string, idempotencyKey: string): Promise<Campaign> {
    return lifecycleAction("campaignResume", id, idempotencyKey);
  }

  async function deleteDraft(id: string): Promise<void> {
    await backendVoid(
      BACKEND_PATHS.campaignById,
      { method: "DELETE", locale },
      { id },
    );
    queryClient.removeQueries({ queryKey: queryKeys.campaign(id) });
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.campaignsAll() }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignProgress(id),
      }),
      queryClient.invalidateQueries({ queryKey: queryKeys.campaignReview(id) }),
    ]);
  }

  async function copy(id: string, idempotencyKey: string): Promise<Campaign> {
    const copied = await backendJson<Campaign>(
      BACKEND_PATHS.campaignCopy,
      {
        method: "POST",
        locale,
        headers: { [HEADERS.idempotencyKey]: idempotencyKey },
        body: {},
      },
      { id },
    );
    queryClient.setQueryData(queryKeys.campaign(copied.id), copied);
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.campaignsAll() }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignProgress(copied.id),
      }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.campaignReview(copied.id),
      }),
    ]);
    return copied;
  }

  async function schedule(
    id: string,
    scheduledAt: string | null,
  ): Promise<Campaign> {
    const updated = await backendJson<Campaign>(
      BACKEND_PATHS.campaignSchedule,
      { method: "PUT", locale, body: { scheduledAt } },
      { id },
    );
    queryClient.setQueryData(queryKeys.campaign(id), updated);
    await refreshCampaign(id);
    return updated;
  }

  return { cancel, pause, resume, deleteDraft, copy, schedule };
}
