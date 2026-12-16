"use client";

import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import type {
  OrderWebhookConfig,
  OrderWebhookSecret,
} from "@/features/orders/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";

// The organization's inbound order webhook configuration. The signing secret
// itself is never returned here; only the rotate call reveals it once.
export function useOrderWebhook(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.orderWebhook(),
    queryFn: () =>
      backendJson<OrderWebhookConfig>(BACKEND_PATHS.orderWebhook, { locale }),
    enabled,
    placeholderData: keepPreviousData,
  });
}

// Creates or rotates the signing secret. The rotate endpoint is not idempotent
// and its response carries the plaintext secret, so it must never be stored in
// the idempotency store with a client key.
export function useRotateOrderWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (): Promise<OrderWebhookSecret> =>
      backendJson<OrderWebhookSecret>(BACKEND_PATHS.orderWebhookRotate, {
        method: "POST",
        body: {},
        locale,
      }),
    onSuccess: async (result) => {
      queryClient.setQueryData(queryKeys.orderWebhook(), result.config);
      await queryClient.invalidateQueries({
        queryKey: queryKeys.orderWebhook(),
      });
    },
  });
}

export function useUpdateOrderWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { enabled: boolean }) =>
      backendJson<OrderWebhookConfig>(BACKEND_PATHS.orderWebhook, {
        method: "PUT",
        body: input,
        locale,
      }),
    onSuccess: async (config) => {
      queryClient.setQueryData(queryKeys.orderWebhook(), config);
      await queryClient.invalidateQueries({
        queryKey: queryKeys.orderWebhook(),
      });
    },
  });
}

export function useDeleteOrderWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () =>
      backendVoid(BACKEND_PATHS.orderWebhook, { method: "DELETE", locale }),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: queryKeys.orderWebhook() }),
  });
}
