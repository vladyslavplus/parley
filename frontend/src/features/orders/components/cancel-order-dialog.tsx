"use client";

import { useLocale, useTranslations } from "next-intl";
import { useState } from "react";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { useOrderMutations } from "@/features/orders/hooks/use-order-mutations";
import { isUnsettledWrite } from "@/features/orders/lib/unsettled-write";
import type { Order } from "@/features/orders/types";
import { formatCurrency } from "@/lib/formatters";
import { showSuccessToast } from "@/lib/toasts";

interface Props {
  order: Order | null;
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

// Confirms the cancellation of one order. The cancellation is a new negative
// row; the order itself stays in the history.
export function CancelOrderDialog({ order, open, onOpenChange }: Props) {
  const t = useTranslations("crm.orders.cancel");
  const locale = useLocale();
  const { cancelOrder } = useOrderMutations();
  const [attempt] = useState(() => new AttemptKey());

  const invoice = order?.externalRef ?? "";
  const amount = order
    ? formatCurrency(Number(order.totalAmount), order.currency, locale)
    : "";

  async function handleConfirm() {
    if (!order) return;
    try {
      await cancelOrder(order.id, attempt.next(order.id));
    } catch (caught) {
      if (!isUnsettledWrite(caught)) attempt.finish();
      throw caught;
    }
    attempt.finish();
    showSuccessToast(t("cancelled", { invoice }));
  }

  return (
    <ConfirmDialog
      open={open}
      onOpenChange={(nextOpen) => {
        if (!nextOpen) attempt.finish();
        onOpenChange(nextOpen);
      }}
      title={t("title")}
      description={t("description", { invoice, amount })}
      confirmLabel={t("confirm")}
      cancelLabel={t("keep")}
      destructive
      onConfirm={handleConfirm}
    />
  );
}
