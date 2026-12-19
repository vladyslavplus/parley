"use client";

import type {
  ColumnDef,
  OnChangeFn,
  VisibilityState,
} from "@tanstack/react-table";
import type { UseQueryResult } from "@tanstack/react-query";
import { Plus, RefreshCw } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";

import {
  DataTable,
  DataTableColumnsMenu,
  DataTableDensityToggle,
  DataTableSearchFilterBar,
  type TableDensity,
} from "@/components/data-table";
import type { FilterDimension } from "@/components/filters/types";
import { Button } from "@/components/ui/button";
import type { Permission } from "@/constants/permissions";
import { CrmBulkBar } from "@/features/crm/components/crm-bulk-bar";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import type { CrmListState } from "@/features/crm/hooks/use-crm-list-state";
import type { BulkTagMode, CrmEntityNamespace } from "@/features/crm/types";
import { Can } from "@/features/session/components/can";
import { showSuccessToast, useUndoToast } from "@/lib/toasts";

interface CrmListRecord {
  id: string;
}

interface CrmListPage<T> {
  items: T[];
  nextCursor?: string | null;
}

interface CrmBulkHandlers {
  writePermission: Permission;
  deletePermission: Permission;
  assignOwner: (ids: string[], ownerId: string) => Promise<unknown>;
  deleteRecords: (ids: string[]) => Promise<unknown>;
  restoreRecord: (id: string) => Promise<unknown>;
  tagContacts?: (
    ids: string[],
    mode: BulkTagMode,
    tagIds: string[],
  ) => Promise<unknown>;
  addToSegment?: (
    ids: string[],
    segmentId: string,
    segmentName: string,
    idempotencyKey: string,
  ) => Promise<number>;
}

interface CrmPreviewProps<T> {
  record: T | null;
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

interface Props<T extends CrmListRecord> {
  namespace: CrmEntityNamespace;
  list: CrmListState;
  query: Pick<
    UseQueryResult<CrmListPage<T>, Error>,
    "data" | "isPending" | "isFetching" | "isError" | "refetch"
  >;
  columns: ColumnDef<T, unknown>[];
  filters: readonly FilterDimension[];
  density?: TableDensity;
  onDensityChange?: (density: TableDensity) => void;
  columnVisibility?: VisibilityState;
  onColumnVisibilityChange?: OnChangeFn<VisibilityState>;
  /** Any entity filter is set; shows the reset control in the toolbar and the reset action of the empty list. */
  filtersActive: boolean;
  /** Clears entity filters. Search and paging reset is handled here. */
  onResetFilters: () => void;
  createPermission: Permission;
  onCreate: () => void;
  toolbarActions?: ReactNode;
  notice?: ReactNode;
  bulk: CrmBulkHandlers;
  renderPreview: (props: CrmPreviewProps<T>) => ReactNode;
  dialogs?: ReactNode;
}

export function CrmRecordListView<T extends CrmListRecord>({
  namespace,
  list,
  query,
  columns,
  filters,
  density,
  onDensityChange,
  columnVisibility,
  onColumnVisibilityChange,
  filtersActive,
  onResetFilters,
  createPermission,
  onCreate,
  toolbarActions,
  notice,
  bulk,
  renderPreview,
  dialogs,
}: Props<T>) {
  const t = useTranslations(namespace);
  const tCrm = useTranslations("crm");
  const tFilters = useTranslations("crm.filters");
  const undoToast = useUndoToast();

  const [selectedRecord, setSelectedRecord] = useState<T | null>(null);
  const [previewOpen, setPreviewOpen] = useState(false);

  const records = query.data?.items ?? [];
  const nextCursor = query.data?.nextCursor ?? null;
  const { after, pageSize, setPageSize, resetPaging } = list.paging;

  function handleReset() {
    list.clearSearch();
    onResetFilters();
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-bold tracking-tight text-foreground">
            {t("title")}
          </h1>
          <p className="text-xs text-muted-foreground">{t("subtitle")}</p>
        </div>

        <Can permission={createPermission}>
          <Button
            variant="primary"
            onClick={onCreate}
            className="gap-1.5 self-start px-3 text-xs sm:self-auto"
          >
            <Plus className="h-4 w-4" />
            <span>{t("create")}</span>
          </Button>
        </Can>
      </div>

      {notice}

      <DataTable
        data={records}
        columns={columns}
        getRowId={(row) => row.id}
        loading={query.isPending && !query.data}
        isFetching={query.isFetching}
        manualPagination
        manualSorting
        density={density}
        onDensityChange={onDensityChange}
        columnVisibility={columnVisibility}
        onColumnVisibilityChange={onColumnVisibilityChange}
        onRowClick={(row) => {
          setSelectedRecord(row);
          setPreviewOpen(true);
        }}
        toolbar={
          <DataTableSearchFilterBar
            searchInput={list.searchInput}
            onSearchInputChange={list.setSearchInput}
            onClearSearch={list.clearSearch}
            searchPlaceholder={t("searchPlaceholder")}
            filters={filters}
            hasActiveFilters={Boolean(list.q || after || filtersActive)}
            onResetFilters={handleReset}
            actions={
              <>
                {toolbarActions}
                <DataTableDensityToggle />
                <DataTableColumnsMenu />
              </>
            }
          />
        }
        sorting={list.sorting}
        onSortingChange={list.onSortingChange}
        emptyTitle={query.isError ? t("loadError") : t("empty.title")}
        emptyDescription={query.isError ? undefined : t("empty.description")}
        emptyAction={
          query.isError ? (
            <div className="flex items-center justify-center gap-2">
              <Button
                variant="secondary"
                onClick={() => void query.refetch()}
                className="gap-1.5 px-3 text-xs"
              >
                <RefreshCw className="h-3.5 w-3.5" />
                <span>{t("retry")}</span>
              </Button>
              {after && (
                <Button
                  variant="secondary"
                  onClick={resetPaging}
                  className="gap-1.5 px-3 text-xs"
                >
                  <span>{t("resetPaging")}</span>
                </Button>
              )}
            </div>
          ) : list.q || filtersActive || after ? (
            <Button
              variant="secondary"
              onClick={handleReset}
              className="px-3 text-xs"
            >
              {tFilters("reset")}
            </Button>
          ) : (
            <Can permission={createPermission}>
              <Button
                variant="primary"
                onClick={onCreate}
                className="gap-1.5 px-3 text-xs"
              >
                <Plus className="h-4 w-4" />
                <span>{t("create")}</span>
              </Button>
            </Can>
          )
        }
        paginationSlot={
          <KeysetPagination
            hasPreviousPage={list.paging.hasPreviousPage}
            hasNextPage={Boolean(nextCursor)}
            onPreviousPage={list.paging.handlePreviousPage}
            onNextPage={() => list.paging.handleNextPage(nextCursor)}
            pageSize={pageSize}
            onPageSizeChange={setPageSize}
            itemCount={records.length}
          />
        }
        bulkActions={(selectedRows, clearSelection) => {
          const ids = selectedRows.map((r) => r.id);
          return (
            <CrmBulkBar
              selectedCount={selectedRows.length}
              writePermission={bulk.writePermission}
              deletePermission={bulk.deletePermission}
              onAssignOwner={async (ownerId) => {
                await bulk.assignOwner(ids, ownerId);
                showSuccessToast(tCrm("bulk.assigned", { count: ids.length }));
              }}
              onDelete={async () => {
                await bulk.deleteRecords(ids);
                undoToast({
                  message: tCrm("bulk.deleted", { count: ids.length }),
                  onUndo: async () => {
                    for (const id of ids) {
                      await bulk.restoreRecord(id);
                    }
                  },
                });
              }}
              onTagContacts={
                bulk.tagContacts
                  ? async (mode, tagIds) => {
                      await bulk.tagContacts!(ids, mode, tagIds);
                    }
                  : undefined
              }
              onAddToSegment={
                bulk.addToSegment
                  ? async (segmentId, segmentName, idempotencyKey) =>
                      bulk.addToSegment!(
                        ids,
                        segmentId,
                        segmentName,
                        idempotencyKey,
                      )
                  : undefined
              }
              clearSelection={clearSelection}
            />
          );
        }}
      />

      {renderPreview({
        record: selectedRecord,
        open: previewOpen,
        onOpenChange: setPreviewOpen,
      })}

      {dialogs}
    </div>
  );
}
