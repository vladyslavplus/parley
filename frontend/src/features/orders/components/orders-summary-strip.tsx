"use client";

import { useLocale, useTranslations } from "next-intl";
import { TableProgressBar } from "@/components/data-table/table-progress-bar";
import { Skeleton } from "@/components/ui/skeleton";
import type { OrderFilters } from "@/features/orders/types";
import { useOrdersSummary } from "@/features/orders/hooks/use-orders";
import { formatCurrency, formatNumber } from "@/lib/formatters";

interface Props {
  filters: OrderFilters;
}

// Totals of the orders the list shows under the same filters.
export function OrdersSummaryStrip({ filters }: Props) {
  const t = useTranslations("crm.orders.summary");
  const locale = useLocale();
  const summary = useOrdersSummary(filters);
  const data = summary.data;

  const items = data
    ? [
        {
          label: t("items.orders"),
          value: formatNumber(Number(data.orders), locale),
        },
        {
          label: t("items.cancellations"),
          value: formatNumber(Number(data.cancellations), locale),
        },
        {
          label: t("items.netRevenue"),
          value: formatCurrency(Number(data.netRevenue), data.currency, locale),
        },
        {
          label: t("items.customers"),
          value: formatNumber(Number(data.customers), locale),
        },
      ]
    : [];

  return (
    <section aria-label={t("label")} className="space-y-1.5">
      <TableProgressBar active={summary.isFetching && Boolean(data)} />
      {summary.isPending && !data ? (
        <div className="grid grid-cols-2 gap-px overflow-hidden rounded-[var(--radius-card)] border border-border bg-border sm:grid-cols-4">
          {[0, 1, 2, 3].map((index) => (
            <div key={index} className="bg-card px-4 py-3">
              <Skeleton className="mb-2 h-3 w-20" />
              <Skeleton className="h-5 w-28" />
            </div>
          ))}
        </div>
      ) : (
        <dl className="grid grid-cols-2 gap-px overflow-hidden rounded-[var(--radius-card)] border border-border bg-border sm:grid-cols-4">
          {items.map((item) => (
            <div key={item.label} className="bg-card px-4 py-3">
              <dt className="text-xs text-muted-foreground">{item.label}</dt>
              <dd className="mt-1 text-base font-semibold tabular-nums text-foreground whitespace-nowrap">
                {item.value}
              </dd>
            </div>
          ))}
        </dl>
      )}
    </section>
  );
}
