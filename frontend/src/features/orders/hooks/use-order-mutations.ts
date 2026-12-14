"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useLocale } from "next-intl";
import { queryKeys } from "@/constants/query-keys";
import { HEADERS } from "@/constants/session";
import { BACKEND_PATHS } from "@/constants/routes";
import type { Order } from "@/features/orders/types";
import { backendJson } from "@/lib/api/bff-client";
import type { Schemas } from "@/lib/api/schemas";

export type RecordOrderInput = Schemas["RecordOrderRequest"];

// Every write takes the Idempotency-Key of its attempt: a retry of the same
// attempt replays the stored answer instead of recording a second order.
export function useOrderMutations() {
  const locale = useLocale();
  const queryClient = useQueryClient();

  // An order moves the contact's last order and RFM figures, and adds a
  // timeline entry, so those caches refresh with the orders themselves.
  function refreshAfterChange() {
    return Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.ordersAll() }),
      queryClient.invalidateQueries({ queryKey: queryKeys.contactsAll() }),
      queryClient.invalidateQueries({ queryKey: queryKeys.activitiesAll() }),
    ]);
  }

  async function recordOrder(
    body: RecordOrderInput,
    idempotencyKey: string,
  ): Promise<Order> {
    try {
      const created = await backendJson<Order>(BACKEND_PATHS.orders, {
        method: "POST",
        body,
        headers: { [HEADERS.idempotencyKey]: idempotencyKey },
        locale,
      });
      await refreshAfterChange();
      return created;
    } catch (error) {
      // A rejected write may still have changed the list (for example a
      // conflicting cancel), so the caches refresh on failure too.
      void refreshAfterChange();
      throw error;
    }
  }

  async function cancelOrder(
    orderId: string,
    idempotencyKey: string,
  ): Promise<Order> {
    try {
      const cancellation = await backendJson<Order>(
        BACKEND_PATHS.orderCancel,
        {
          method: "POST",
          headers: { [HEADERS.idempotencyKey]: idempotencyKey },
          locale,
        },
        { id: orderId },
      );
      await refreshAfterChange();
      return cancellation;
    } catch (error) {
      void refreshAfterChange();
      throw error;
    }
  }

  return { recordOrder, cancelOrder };
}
