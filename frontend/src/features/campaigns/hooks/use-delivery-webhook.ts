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
  DeliveryWebhookConfig,
  DeliveryWebhookSecret,
} from "@/features/campaigns/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";

// The organization's inbound delivery webhook configuration. The signing secret
// itself is never returned here; only the rotate call reveals it once.
export function useDeliveryWebhook(enabled: boolean) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.deliveryWebhook(),
    queryFn: () =>
      backendJson<DeliveryWebhookConfig>(BACKEND_PATHS.deliveryWebhook, {
        locale,
      }),
    enabled,
    placeholderData: keepPreviousData,
  });
}

// Creates or rotates the signing secret. The rotate endpoint is not idempotent
// and its response carries the plaintext secret, so it must never be stored in
// the idempotency store with a client key.
export function useRotateDeliveryWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (): Promise<DeliveryWebhookSecret> =>
      backendJson<DeliveryWebhookSecret>(BACKEND_PATHS.deliveryWebhookRotate, {
        method: "POST",
        body: {},
        locale,
      }),
    onSuccess: async (result) => {
      queryClient.setQueryData(queryKeys.deliveryWebhook(), result.config);
      await queryClient.invalidateQueries({
        queryKey: queryKeys.deliveryWebhook(),
      });
    },
  });
}

export function useUpdateDeliveryWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { enabled: boolean }) =>
      backendJson<DeliveryWebhookConfig>(BACKEND_PATHS.deliveryWebhook, {
        method: "PUT",
        body: input,
        locale,
      }),
    onSuccess: async (config) => {
      queryClient.setQueryData(queryKeys.deliveryWebhook(), config);
      await queryClient.invalidateQueries({
        queryKey: queryKeys.deliveryWebhook(),
      });
    },
  });
}

export function useDeleteDeliveryWebhook() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () =>
      backendVoid(BACKEND_PATHS.deliveryWebhook, { method: "DELETE", locale }),
    onSuccess: () =>
      queryClient.invalidateQueries({
        queryKey: queryKeys.deliveryWebhook(),
      }),
  });
}
