"use client";

import {
  keepPreviousData,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import { HEADERS } from "@/constants/session";
import type {
  Suppression,
  SuppressionFilters,
  SuppressionPage,
} from "@/features/campaigns/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";

// One keyset page of the organization's suppressed addresses. Search, reason,
// sort and the cursor come from the URL through the table state.
export function useSuppressions(filters: SuppressionFilters = {}) {
  const locale = useLocale();
  const normalized = {
    q: filters.q?.trim() || undefined,
    reason: filters.reason || undefined,
    sort: filters.sort || "suppressed_at",
    order: filters.order || "desc",
    after: filters.after || undefined,
    limit: filters.limit ?? LIMITS.libraryPageSize,
  };
  return useQuery({
    queryKey: queryKeys.suppressionsList(normalized),
    queryFn: () =>
      backendJson<SuppressionPage>(BACKEND_PATHS.suppressions, {
        locale,
        query: normalized,
      }),
    staleTime: LIMITS.queryStaleTimeMs,
    placeholderData: keepPreviousData,
  });
}

// Manual suppression writes. Adding takes the Idempotency-Key of its attempt
// so a retried request cannot create a second row for the same address.
export function useSuppressionMutations() {
  const locale = useLocale();
  const queryClient = useQueryClient();

  async function refreshSuppressions() {
    await queryClient.invalidateQueries({
      queryKey: queryKeys.suppressionsAll(),
    });
  }

  async function create(
    email: string,
    idempotencyKey: string,
  ): Promise<Suppression> {
    const created = await backendJson<Suppression>(BACKEND_PATHS.suppressions, {
      method: "POST",
      body: { email },
      headers: { [HEADERS.idempotencyKey]: idempotencyKey },
      locale,
    });
    await refreshSuppressions();
    return created;
  }

  async function remove(id: string): Promise<void> {
    await backendVoid(
      BACKEND_PATHS.suppressionById,
      { method: "DELETE", locale },
      { id },
    );
    await refreshSuppressions();
  }

  return { create, remove };
}
