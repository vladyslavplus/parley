"use client";

import type { ColumnDef } from "@tanstack/react-table";
import { Ban, Plus } from "lucide-react";
import { useFormatter, useLocale, useTranslations } from "next-intl";
import { parseAsString, useQueryState } from "nuqs";
import { useState } from "react";
import {
  DataTable,
  DataTableSearchFilterBar,
  useServerTableState,
} from "@/components/data-table";
import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { PERMISSIONS } from "@/constants/permissions";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import { CancelOrderDialog } from "@/features/orders/components/cancel-order-dialog";
import { OrderDateRangeFilter } from "@/features/orders/components/order-date-range-filter";
import { RecordOrderDialog } from "@/features/orders/components/record-order-dialog";
import { useOrders } from "@/features/orders/hooks/use-orders";
import { ORDER_SORTS, type Order } from "@/features/orders/types";
import { Can } from "@/features/session/components/can";
import { useMe } from "@/lib/api/hooks/use-api";
import { formatCurrency } from "@/lib/formatters";
import {
  displayTimeZone,
  parseUtc,
  toZonedAuditDateRangeUtc,
} from "@/lib/time-zones";

interface Props {
  contactId: string;
}

export function OrdersPanel({ contactId }: Props) {
  const t = useTranslations("crm.orders");
  const locale = useLocale();
  const format = useFormatter();
  const [from, setFrom] = useQueryState(
    "orderedFrom",
    parseAsString.withDefault(""),
  );
  const [to, setTo] = useQueryState("orderedTo", parseAsString.withDefault(""));
  const tableState = useServerTableState({
    defaultSort: "ordered",
    defaultOrder: "desc",
    allowedSorts: ORDER_SORTS,
  });
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const dateRange = toZonedAuditDateRangeUtc(from, to, timeZone);
  const [recordOpen, setRecordOpen] = useState(false);
  const [cancelTarget, setCancelTarget] = useState<Order | null>(null);

  const orders = useOrders(
    {
      contactId,
      q: tableState.q || undefined,
      orderedFrom: dateRange.from,
      orderedTo: dateRange.to,
      sort: tableState.sort,
      order: tableState.order,
      after: tableState.after,
      limit: tableState.pageSize,
    },
    { enabled: !dateRange.invalidRange },
  );

  if (orders.isError && !orders.data) {
    return <Alert>{t("loadFailed")}</Alert>;
  }

  const rows = dateRange.invalidRange ? [] : (orders.data?.items ?? []);

  const columns: ColumnDef<Order, unknown>[] = [
    {
      id: "invoice",
      accessorKey: "externalRef",
      header: t("columns.invoice"),
      enableSorting: false,
      cell: ({ row }) => (
        <div className="flex items-center gap-2">
          <span className="font-mono text-[11px] text-foreground">
            {row.original.externalRef}
          </span>
          {row.original.isCancellation ? (
            <span className="inline-flex items-center rounded px-1.5 py-0.5 text-[11px] font-medium bg-destructive/10 text-destructive">
              {t("cancellation")}
            </span>
          ) : null}
        </div>
      ),
    },
    {
      id: "ordered",
      size: 170,
      accessorKey: "orderedAt",
      header: t("columns.ordered"),
      enableSorting: true,
      cell: ({ row }) => (
        <span className="text-xs text-foreground whitespace-nowrap">
          {format.dateTime(parseUtc(row.original.orderedAt), {
            dateStyle: "medium",
            timeZone,
          })}
        </span>
      ),
    },
    {
      id: "lines",
      size: 110,
      accessorKey: "lineCount",
      header: t("columns.lines"),
      enableSorting: false,
      cell: ({ row }) => (
        <span className="text-xs text-muted-foreground tabular-nums">
          {row.original.lineCount}
        </span>
      ),
    },
    {
      id: "amount",
      size: 150,
      accessorKey: "totalAmount",
      header: t("columns.total"),
      enableSorting: true,
      cell: ({ row }) => (
        <span className="text-xs font-medium text-foreground tabular-nums whitespace-nowrap">
          {formatCurrency(
            Number(row.original.totalAmount),
            row.original.currency,
            locale,
          )}
        </span>
      ),
    },
    {
      id: "actions",
      size: 56,
      header: t("columns.actions"),
      enableSorting: false,
      cell: ({ row }) => {
        const order = row.original;
        if (order.isCancellation || order.isCancelled) return null;
        return (
          <Can permission={PERMISSIONS.ordersWrite}>
            <Button
              type="button"
              variant="secondary"
              className="h-6 w-6 p-0"
              aria-label={t("cancel.actionFor", { invoice: order.externalRef })}
              title={t("cancel.actionFor", { invoice: order.externalRef })}
              onClick={() => setCancelTarget(order)}
            >
              <Ban className="h-3.5 w-3.5" aria-hidden="true" />
            </Button>
          </Can>
        );
      },
    },
  ];

  const hasActiveFilters = Boolean(
    tableState.q || tableState.after || from || to,
  );

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-3">
        <h3 className="text-sm font-semibold text-foreground">{t("title")}</h3>
        <Can permission={PERMISSIONS.ordersWrite}>
          <Button
            variant="primary"
            onClick={() => setRecordOpen(true)}
            className="gap-1.5 px-3 text-xs"
          >
            <Plus className="h-3.5 w-3.5" aria-hidden="true" />
            <span>{t("record.button")}</span>
          </Button>
        </Can>
      </div>
      {dateRange.invalidRange ? (
        <Alert tone="error">{t("invalidDateRange")}</Alert>
      ) : null}
      <DataTable
        data={rows}
        columns={columns}
        getRowId={(row) => row.id}
        loading={!dateRange.invalidRange && orders.isPending && !orders.data}
        isFetching={orders.isFetching}
        manualPagination
        manualSorting
        sorting={tableState.sorting}
        onSortingChange={tableState.onSortingChange}
        emptyTitle={hasActiveFilters ? t("emptyFiltered") : t("empty")}
        toolbar={
          <DataTableSearchFilterBar
            searchInput={tableState.searchInput}
            onSearchInputChange={tableState.setSearchInput}
            onClearSearch={tableState.clearSearch}
            searchPlaceholder={t("searchPlaceholder")}
            hasActiveFilters={hasActiveFilters}
            onResetFilters={() =>
              tableState.resetAll(() => {
                void setFrom("");
                void setTo("");
              })
            }
          >
            <OrderDateRangeFilter
              from={from}
              to={to}
              onChange={(range) => {
                void setFrom(range.from);
                void setTo(range.to);
                tableState.resetPaging();
              }}
            />
          </DataTableSearchFilterBar>
        }
        paginationSlot={
          <KeysetPagination
            hasPreviousPage={tableState.hasPreviousPage}
            hasNextPage={Boolean(orders.data?.nextCursor)}
            onPreviousPage={tableState.handlePreviousPage}
            onNextPage={() =>
              tableState.handleNextPage(orders.data?.nextCursor ?? null)
            }
            pageSize={tableState.pageSize}
            onPageSizeChange={tableState.setPageSize}
            itemCount={rows.length}
          />
        }
      />
      <RecordOrderDialog
        open={recordOpen}
        onOpenChange={setRecordOpen}
        contactId={contactId}
      />
      <CancelOrderDialog
        order={cancelTarget}
        open={cancelTarget !== null}
        onOpenChange={(open) => {
          if (!open) setCancelTarget(null);
        }}
      />
    </div>
  );
}
