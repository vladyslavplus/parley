"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import { HEADERS } from "@/constants/session";
import type { SegmentMembersUpdate } from "@/features/crm/types";
import { backendJson } from "@/lib/api/bff-client";
import type { Schemas } from "@/lib/api/schemas";

// Manual segment memberships. Every write carries the Idempotency-Key of its
// attempt; the segment lists and live previews refresh afterwards.
export function useSegmentMembers() {
  const locale = useLocale();
  const queryClient = useQueryClient();

  async function refreshSegments() {
    await queryClient.invalidateQueries({ queryKey: queryKeys.segmentsAll() });
  }

  async function addSegmentMembers(
    segmentId: string,
    contactIds: string[],
    idempotencyKey: string,
  ): Promise<SegmentMembersUpdate> {
    const body: Schemas["SegmentMembersRequest"] = { contactIds };
    const result = await backendJson<SegmentMembersUpdate>(
      BACKEND_PATHS.segmentMembers,
      {
        method: "POST",
        body,
        locale,
        headers: { [HEADERS.idempotencyKey]: idempotencyKey },
      },
      { id: segmentId },
    );
    await refreshSegments();
    return result;
  }

  return { addSegmentMembers };
}
