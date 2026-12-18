"use client";

import type { ColumnDef } from "@tanstack/react-table";
import { Plus, Trash2 } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { parseAsString, useQueryState } from "nuqs";
import { useState } from "react";

import {
  DataTable,
  DataTableSearchFilterBar,
  useServerTableState,
} from "@/components/data-table";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { PERMISSIONS } from "@/constants/permissions";
import { contactRecordRoute } from "@/constants/routes";
import { AddSuppressionDialog } from "@/features/campaigns/components/add-suppression-dialog";
import { SuppressionReasonBadge } from "@/features/campaigns/components/suppression-reason-badge";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { useSuppressionReasonDimension } from "@/features/campaigns/hooks/use-suppression-reason-dimension";
import {
  useSuppressionMutations,
  useSuppressions,
} from "@/features/campaigns/hooks/use-suppressions";
import {
  SUPPRESSION_SORTS,
  isRemovableSuppressionReason,
  type Suppression,
} from "@/features/campaigns/types";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import { useCan } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { useMe } from "@/lib/api/hooks/use-api";
import { formatDateTime } from "@/lib/formatters";
import { displayTimeZone } from "@/lib/time-zones";
import { showSuccessToast } from "@/lib/toasts";

// Manual suppression list: every address that is skipped by campaigns, why it
// was suppressed and when. Search, reason filter, sort and paging live in the URL.
export function SuppressionsPanel() {
  const t = useTranslations("campaigns.suppressions");
  const locale = useLocale();
  const errorText = useErrorText();
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const canManage = useCan(PERMISSIONS.campaignsManage);
  const { remove } = useSuppressionMutations();

  const [addOpen, setAddOpen] = useState(false);
  const [removing, setRemoving] = useState<Suppression | null>(null);

  const tableState = useServerTableState({
    defaultSort: "suppressed_at",
    defaultOrder: "desc",
    allowedSorts: SUPPRESSION_SORTS,
  });
  const [reason, setReason] = useQueryState(
    "reason",
    parseAsString.withDefault(""),
  );
  const [, setAfter] = useQueryState("after", parseAsString.withDefault(""));
  const reasonDimension = useSuppressionReasonDimension({
    value: reason,
    onChange: (next) => {
      void setReason(next || null);
      void setAfter("");
    },
  });

  const query = useSuppressions({
    q: tableState.q || undefined,
    reason: reason || undefined,
    sort: tableState.sort,
    order: tableState.order,
    after: tableState.after || null,
    limit: tableState.pageSize,
  });
  const rows = query.data?.items ?? [];

  async function confirmRemove() {
    if (!removing) return;
    await remove(removing.id);
    showSuccessToast(t("removedToast", { email: removing.email }));
  }

  const columns: ColumnDef<Suppression, unknown>[] = [
    {
      id: "email",
      accessorKey: "email",
      header: t("columns.email"),
      cell: ({ row }) => {
        const { email, contactId } = row.original;
        if (contactId) {
          return (
            <Link
              href={contactRecordRoute(contactId)}
              className="rounded-sm font-mono text-[11px] text-foreground underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {email}
            </Link>
          );
        }
        return (
          <span className="font-mono text-[11px] text-foreground">{email}</span>
        );
      },
    },
    {
      id: "reason",
      header: t("columns.reason"),
      size: 150,
      enableSorting: false,
      cell: ({ row }) => (
        <SuppressionReasonBadge reason={row.original.reason} />
      ),
    },
    {
      id: "suppressed_at",
      accessorKey: "suppressedAt",
      header: t("columns.suppressedAt"),
      size: 200,
      cell: ({ row }) => (
        <span className="whitespace-nowrap text-xs tabular-nums text-muted-foreground">
          {formatDateTime(row.original.suppressedAt, locale, timeZone)}
        </span>
      ),
    },
    ...(canManage
      ? [
          {
            id: "actions",
            header: "",
            size: 56,
            enableSorting: false,
            cell: ({ row }) =>
              isRemovableSuppressionReason(row.original.reason) ? (
                <div className="flex items-center justify-end">
                  <Button
                    type="button"
                    variant="secondary"
                    className="h-6 w-6 p-0 text-muted-foreground hover:bg-destructive/10 hover:text-destructive"
                    aria-label={`${t("removeAction")}: ${row.original.email}`}
                    title={t("removeAction")}
                    onClick={() => setRemoving(row.original)}
                  >
                    <Trash2 className="h-3.5 w-3.5" aria-hidden="true" />
                  </Button>
                </div>
              ) : null,
          } satisfies ColumnDef<Suppression, unknown>,
        ]
      : []),
  ];

  const createButton = canManage ? (
    <Button
      type="button"
      variant="primary"
      onClick={() => setAddOpen(true)}
      className="gap-1.5 px-3 text-xs"
    >
      <Plus className="h-4 w-4" aria-hidden="true" />
      <span>{t("add.button")}</span>
    </Button>
  ) : null;

  const filtered = Boolean(tableState.q || reason);

  return (
    <>
      <DataTable
        data={rows}
        columns={columns}
        getRowId={(row) => row.id}
        loading={query.isPending && !query.data}
        isFetching={query.isFetching}
        manualPagination
        manualSorting
        sorting={tableState.sorting}
        onSortingChange={tableState.onSortingChange}
        emptyTitle={
          query.isError
            ? errorText(query.error)
            : filtered
              ? t("emptyFiltered.title")
              : t("empty.title")
        }
        emptyDescription={
          query.isError
            ? undefined
            : filtered
              ? t("emptyFiltered.description")
              : t("empty.description")
        }
        emptyAction={
          query.isError ? (
            <Button
              type="button"
              variant="secondary"
              onClick={() => void query.refetch()}
              className="px-3 text-xs"
            >
              {t("retry")}
            </Button>
          ) : filtered ? null : (
            createButton
          )
        }
        toolbar={
          <DataTableSearchFilterBar
            searchInput={tableState.searchInput}
            onSearchInputChange={tableState.setSearchInput}
            onClearSearch={tableState.clearSearch}
            searchPlaceholder={t("searchPlaceholder")}
            filters={[reasonDimension]}
            actions={createButton}
          />
        }
        paginationSlot={
          <KeysetPagination
            hasPreviousPage={tableState.hasPreviousPage}
            hasNextPage={Boolean(query.data?.nextCursor)}
            onPreviousPage={tableState.handlePreviousPage}
            onNextPage={() =>
              tableState.handleNextPage(query.data?.nextCursor ?? null)
            }
            pageSize={tableState.pageSize}
            onPageSizeChange={tableState.setPageSize}
            itemCount={rows.length}
          />
        }
      />

      <AddSuppressionDialog open={addOpen} onOpenChange={setAddOpen} />

      <ConfirmDialog
        open={removing !== null}
        onOpenChange={(open) => {
          if (!open) setRemoving(null);
        }}
        title={t("confirmRemove.title")}
        description={t("confirmRemove.description", {
          email: removing?.email ?? "",
        })}
        confirmLabel={t("confirmRemove.confirm")}
        onConfirm={confirmRemove}
        destructive
      />
    </>
  );
}
