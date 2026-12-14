"use client";

import {
  keepPreviousData,
  queryOptions,
  useQuery,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import type {
  OrderFilters,
  OrderPage,
  OrderQueryFilters,
  OrdersQuery,
  OrdersSummary,
} from "@/features/orders/types";
import { backendJson } from "@/lib/api/bff-client";

// Filters shared by the list and the summary: the summary counts the same rows.
function normalizeFilters(filters: OrderFilters): OrderQueryFilters {
  return {
    q: filters.q || undefined,
    contactId: filters.contactId || undefined,
    companyId: filters.companyId || undefined,
    orderedFrom: filters.orderedFrom || undefined,
    orderedTo: filters.orderedTo || undefined,
    source: filters.source || undefined,
    cancellations: filters.cancellations || undefined,
  };
}

export function ordersSummaryQueryOptions(
  filters: OrderFilters = {},
  locale: string,
) {
  const normalized = normalizeFilters(filters);
  return queryOptions({
    queryKey: queryKeys.ordersSummary(normalized),
    queryFn: () =>
      backendJson<OrdersSummary>(BACKEND_PATHS.ordersSummary, {
        locale,
        query: normalized,
      }),
    placeholderData: keepPreviousData,
    staleTime: LIMITS.queryStaleTimeMs,
  });
}

export function useOrdersSummary(
  filters: OrderFilters = {},
  options?: { enabled?: boolean },
) {
  const locale = useLocale();
  return useQuery({
    ...ordersSummaryQueryOptions(filters, locale),
    ...(options?.enabled !== undefined ? { enabled: options.enabled } : {}),
  });
}

export function ordersListQueryOptions(
  filters: OrderFilters = {},
  locale: string,
) {
  const normalized: OrdersQuery = {
    ...normalizeFilters(filters),
    sort: filters.sort || "ordered",
    order: filters.order || "desc",
    after: filters.after || undefined,
    limit: filters.limit ?? LIMITS.ordersPageSize,
  };

  return queryOptions({
    queryKey: queryKeys.ordersList(normalized),
    queryFn: () =>
      backendJson<OrderPage>(BACKEND_PATHS.orders, {
        locale,
        query: normalized,
      }),
    placeholderData: keepPreviousData,
    staleTime: LIMITS.queryStaleTimeMs,
  });
}

export function useOrders(
  filters: OrderFilters = {},
  options?: { enabled?: boolean },
) {
  const locale = useLocale();
  return useQuery({
    ...ordersListQueryOptions(filters, locale),
    ...(options?.enabled !== undefined ? { enabled: options.enabled } : {}),
  });
}
