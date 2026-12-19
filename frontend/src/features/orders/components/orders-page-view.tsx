"use client";

import type { ColumnDef, VisibilityState } from "@tanstack/react-table";
import { Ban, Plus, Tag, Upload } from "lucide-react";
import { useFormatter, useLocale, useTranslations } from "next-intl";
import { useState } from "react";
import {
  DataTable,
  DataTableColumnsMenu,
  DataTableDensityToggle,
  DataTableSearchFilterBar,
  hiddenColumnsFromVisibility,
  useServerTableState,
  visibilityFromHiddenColumns,
  type TableDensity,
} from "@/components/data-table";
import { useStaticFilter } from "@/components/filters/use-static-filter";
import { Alert } from "@/components/ui/alert";
import { Button, buttonVariants } from "@/components/ui/button";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES, contactRecordRoute } from "@/constants/routes";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import { SavedViewsMenu } from "@/features/crm/components/saved-views-menu";
import {
  SAVED_VIEW_TABLES,
  savedViewDensity,
  savedViewFilter,
  savedViewOrder,
  savedViewPageSize,
  savedViewSort,
  savedViewStatesEqual,
  type SavedTableViewState,
} from "@/features/crm/saved-views/saved-view-state";
import { CancelOrderDialog } from "@/features/orders/components/cancel-order-dialog";
import { OrderDateRangeFilter } from "@/features/orders/components/order-date-range-filter";
import { OrdersSummaryStrip } from "@/features/orders/components/orders-summary-strip";
import { RecordOrderDialog } from "@/features/orders/components/record-order-dialog";
import { useOrders } from "@/features/orders/hooks/use-orders";
import { useOrdersPageFilters } from "@/features/orders/hooks/use-orders-page-filters";
import {
  ORDER_CANCELLATION_FILTERS,
  ORDER_SOURCES,
  ORDER_SORTS,
  type Order,
  type OrderCancellationFilter,
  type OrderFilters,
  type OrderSource,
} from "@/features/orders/types";
import { Can } from "@/features/session/components/can";
import { RequirePermission } from "@/features/session/components/require-permission";
import { useMe } from "@/lib/api/hooks/use-api";
import { Link } from "@/i18n/navigation";
import { formatCurrency } from "@/lib/formatters";
import {
  displayTimeZone,
  parseUtc,
  toZonedAuditDateRangeUtc,
} from "@/lib/time-zones";

// Message keys of the closed sets the API defines.
const SOURCE_LABEL_KEYS = {
  manual: "sources.manual",
  demo_seed: "sources.demoSeed",
  demo_simulated: "sources.demoSimulated",
  csv_import: "sources.csvImport",
  webhook: "sources.webhook",
} as const satisfies Record<OrderSource, string>;

const ORDERS_DEFAULT_VIEW_STATE: SavedTableViewState = {
  filters: {},
  sort: "ordered",
  order: "desc",
  pageSize: LIMITS.defaultTablePageSize,
  density: "compact",
  hiddenColumns: [],
};

const CANCELLATION_LABEL_KEYS = {
  include: "cancellationFilter.include",
  exclude: "cancellationFilter.exclude",
  only: "cancellationFilter.only",
} as const satisfies Record<OrderCancellationFilter, string>;

// Every order of the organization with its totals and filters, as a page.
export function OrdersPageView() {
  return (
    <RequirePermission
      permission={PERMISSIONS.ordersRead}
      redirectTo={ROUTES.app}
    >
      <OrdersPageContent />
    </RequirePermission>
  );
}

function OrdersPageContent() {
  const t = useTranslations("crm.orders");
  const tImport = useTranslations("crm.import");
  const locale = useLocale();
  const format = useFormatter();
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const filters = useOrdersPageFilters();
  const tableState = useServerTableState({
    defaultSort: "ordered",
    defaultOrder: "desc",
    allowedSorts: ORDER_SORTS,
  });
  const [recordOpen, setRecordOpen] = useState(false);
  const [cancelTarget, setCancelTarget] = useState<Order | null>(null);
  const [density, setDensity] = useState<TableDensity>("compact");
  const [columnVisibility, setColumnVisibility] = useState<VisibilityState>({});

  const dateRange = toZonedAuditDateRangeUtc(
    filters.orderedFrom,
    filters.orderedTo,
    timeZone,
  );
  const listFilters: OrderFilters = {
    q: tableState.q || undefined,
    orderedFrom: dateRange.from,
    orderedTo: dateRange.to,
    source: filters.source ?? undefined,
    cancellations: filters.cancellations ?? undefined,
  };
  const orders = useOrders(
    {
      ...listFilters,
      sort: tableState.sort,
      order: tableState.order,
      after: tableState.after,
      limit: tableState.pageSize,
    },
    { enabled: !dateRange.invalidRange },
  );

  const sourceFilter = useStaticFilter({
    key: "source",
    label: t("filters.source"),
    icon: Tag,
    value: filters.source ?? "",
    onChange: (value) => {
      void filters.setSource(
        ORDER_SOURCES.find((option) => option === value) ?? null,
      );
      tableState.resetPaging();
    },
    options: ORDER_SOURCES.map((source) => ({
      id: source,
      label: t(SOURCE_LABEL_KEYS[source]),
    })),
    searchPlaceholder: t("filters.searchSources"),
    emptyLabel: t("filters.noSources"),
  });
  const cancellationFilter = useStaticFilter({
    key: "cancellations",
    label: t("filters.cancellations"),
    icon: Ban,
    value: filters.cancellations ?? "",
    onChange: (value) => {
      void filters.setCancellations(
        ORDER_CANCELLATION_FILTERS.find((option) => option === value) ?? null,
      );
      tableState.resetPaging();
    },
    options: ORDER_CANCELLATION_FILTERS.map((option) => ({
      id: option,
      label: t(CANCELLATION_LABEL_KEYS[option]),
    })),
    searchPlaceholder: t("filters.searchCancellations"),
    emptyLabel: t("filters.noCancellations"),
  });

  const viewState: SavedTableViewState = {
    filters: {
      q: tableState.q,
      orderedFrom: filters.orderedFrom,
      orderedTo: filters.orderedTo,
      source: filters.source ?? "",
      cancellations: filters.cancellations ?? "",
    },
    sort: tableState.sort || "ordered",
    order: tableState.order,
    pageSize: tableState.pageSize,
    density,
    hiddenColumns: hiddenColumnsFromVisibility(columnVisibility),
  };

  function applySavedView(state: SavedTableViewState) {
    const nextQ = savedViewFilter(state, "q");
    tableState.setSearchInput(nextQ);
    void tableState.setQ(nextQ);
    void filters.setOrderedFrom(savedViewFilter(state, "orderedFrom"));
    void filters.setOrderedTo(savedViewFilter(state, "orderedTo"));
    const nextSource = savedViewFilter(state, "source");
    void filters.setSource(
      ORDER_SOURCES.find((option) => option === nextSource) ?? null,
    );
    const nextCancellations = savedViewFilter(state, "cancellations");
    void filters.setCancellations(
      ORDER_CANCELLATION_FILTERS.find(
        (option) => option === nextCancellations,
      ) ?? null,
    );
    tableState.setSort(savedViewSort(state, ORDER_SORTS, "ordered"));
    tableState.setOrder(savedViewOrder(state, "desc"));
    tableState.setPageSize(savedViewPageSize(state));
    tableState.resetPaging();
    setDensity(savedViewDensity(state, "compact"));
    setColumnVisibility(visibilityFromHiddenColumns(state.hiddenColumns));
  }

  function resetTableView() {
    tableState.resetAll(
      () => {
        void filters.setOrderedFrom("");
        void filters.setOrderedTo("");
        void filters.setSource(null);
        void filters.setCancellations(null);
      },
      { sort: "ordered", order: "desc" },
    );
    tableState.setPageSize(LIMITS.defaultTablePageSize);
    tableState.resetPaging();
    setDensity("compact");
    setColumnVisibility({});
  }

  if (orders.isError && !orders.data) {
    return <Alert>{t("loadFailed")}</Alert>;
  }

  const rows = dateRange.invalidRange ? [] : (orders.data?.items ?? []);
  const hasActiveFilters = Boolean(
    tableState.q ||
    tableState.after ||
    filters.orderedFrom ||
    filters.orderedTo ||
    filters.source ||
    filters.cancellations,
  );

  const columns: ColumnDef<Order, unknown>[] = [
    {
      id: "ordered",
      size: 180,
      accessorKey: "orderedAt",
      header: t("columns.ordered"),
      enableSorting: true,
      cell: ({ row }) => (
        <span className="text-xs text-foreground whitespace-nowrap">
          {format.dateTime(parseUtc(row.original.orderedAt), {
            dateStyle: "medium",
            timeStyle: "short",
            timeZone,
          })}
        </span>
      ),
    },
    {
      id: "invoice",
      accessorKey: "externalRef",
      header: t("columns.invoice"),
      enableSorting: false,
      cell: ({ row }) => (
        <span className="font-mono text-[11px] text-foreground">
          {row.original.externalRef}
        </span>
      ),
    },
    {
      id: "contact",
      header: t("columns.contact"),
      enableSorting: false,
      cell: ({ row }) => (
        <Link
          href={contactRecordRoute(row.original.contactId)}
          className="text-xs font-medium text-info hover:underline"
        >
          {row.original.contactName}
        </Link>
      ),
    },
    {
      id: "source",
      header: t("columns.source"),
      enableSorting: false,
      cell: ({ row }) => {
        const source = row.original.source;
        const knownSource = ORDER_SOURCES.find((option) => option === source);
        return (
          <span className="inline-flex items-center rounded px-1.5 py-0.5 text-[11px] font-medium bg-muted text-muted-foreground">
            {knownSource ? t(SOURCE_LABEL_KEYS[knownSource]) : source}
          </span>
        );
      },
    },
    {
      id: "lines",
      size: 90,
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
        <span
          className={
            row.original.isCancellation
              ? "text-xs font-medium text-destructive tabular-nums whitespace-nowrap"
              : "text-xs font-medium text-foreground tabular-nums whitespace-nowrap"
          }
        >
          {formatCurrency(
            Number(row.original.totalAmount),
            row.original.currency,
            locale,
          )}
        </span>
      ),
    },
    {
      id: "status",
      size: 140,
      header: t("columns.status"),
      enableSorting: false,
      cell: ({ row }) => {
        const order = row.original;
        if (order.isCancellation) {
          return (
            <span className="inline-flex items-center rounded px-1.5 py-0.5 text-[11px] font-medium bg-destructive/10 text-destructive">
              {t("cancellation")}
            </span>
          );
        }
        if (order.isCancelled) {
          return (
            <span className="inline-flex items-center rounded px-1.5 py-0.5 text-[11px] font-medium bg-muted text-muted-foreground">
              {t("status.cancelled")}
            </span>
          );
        }
        return (
          <span className="text-[11px] text-muted-foreground">
            {t("status.active")}
          </span>
        );
      },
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

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-bold tracking-tight text-foreground">
            {t("title")}
          </h1>
          <p className="text-xs text-muted-foreground">{t("subtitle")}</p>
        </div>
        <Can permission={PERMISSIONS.ordersWrite}>
          <div className="flex flex-wrap items-center gap-2 self-start sm:self-auto">
            <Link
              href={ROUTES.ordersImport}
              className={buttonVariants({
                variant: "secondary",
                className: "gap-1.5 px-3 text-xs",
              })}
            >
              <Upload className="h-3.5 w-3.5" aria-hidden="true" />
              <span>{tImport("button")}</span>
            </Link>
            <Button
              variant="primary"
              onClick={() => setRecordOpen(true)}
              className="gap-1.5 px-3 text-xs"
            >
              <Plus className="h-4 w-4" aria-hidden="true" />
              <span>{t("record.button")}</span>
            </Button>
          </div>
        </Can>
      </div>

      {dateRange.invalidRange ? (
        <Alert tone="error">{t("invalidDateRange")}</Alert>
      ) : (
        <OrdersSummaryStrip filters={listFilters} />
      )}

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
        density={density}
        onDensityChange={setDensity}
        columnVisibility={columnVisibility}
        onColumnVisibilityChange={setColumnVisibility}
        emptyTitle={hasActiveFilters ? t("emptyFiltered") : t("empty")}
        emptyAction={
          hasActiveFilters ? undefined : (
            <Can permission={PERMISSIONS.ordersWrite}>
              <Button
                variant="primary"
                onClick={() => setRecordOpen(true)}
                className="gap-1.5 px-3 text-xs"
              >
                <Plus className="h-4 w-4" aria-hidden="true" />
                <span>{t("record.button")}</span>
              </Button>
            </Can>
          )
        }
        toolbar={
          <DataTableSearchFilterBar
            searchInput={tableState.searchInput}
            onSearchInputChange={tableState.setSearchInput}
            onClearSearch={tableState.clearSearch}
            searchPlaceholder={t("searchPlaceholder")}
            filters={[sourceFilter, cancellationFilter]}
            hasActiveFilters={hasActiveFilters}
            onResetFilters={() =>
              tableState.resetAll(() => {
                void filters.setOrderedFrom("");
                void filters.setOrderedTo("");
                void filters.setSource(null);
                void filters.setCancellations(null);
              })
            }
            actions={
              <>
                <SavedViewsMenu
                  tableKey={SAVED_VIEW_TABLES.orders}
                  currentState={viewState}
                  isModified={
                    !savedViewStatesEqual(viewState, ORDERS_DEFAULT_VIEW_STATE)
                  }
                  onApply={applySavedView}
                  onReset={resetTableView}
                />
                <DataTableDensityToggle />
                <DataTableColumnsMenu />
              </>
            }
          >
            <OrderDateRangeFilter
              from={filters.orderedFrom}
              to={filters.orderedTo}
              onChange={(range) => {
                void filters.setOrderedFrom(range.from);
                void filters.setOrderedTo(range.to);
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

      <RecordOrderDialog open={recordOpen} onOpenChange={setRecordOpen} />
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
