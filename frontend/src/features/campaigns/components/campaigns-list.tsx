"use client";

import type { ColumnDef } from "@tanstack/react-table";
import { Copy, Plus, Trash2 } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { parseAsString, useQueryState } from "nuqs";
import { useState } from "react";

import { DataTable } from "@/components/data-table/data-table";
import { DataTableSearchFilterBar } from "@/components/data-table/data-table-search-filter-bar";
import { useServerTableState } from "@/components/data-table/use-server-table-state";
import { Button, buttonVariants } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES, campaignRoute } from "@/constants/routes";
import {
  HoldoutHint,
  StatusHint,
  TargetingHint,
} from "@/features/campaigns/components/campaign-hints";
import { CampaignStatusBadge } from "@/features/campaigns/components/campaign-status-badge";
import { useCampaigns } from "@/features/campaigns/hooks/use-campaign-api";
import { useCampaignLifecycle } from "@/features/campaigns/hooks/use-campaign-lifecycle";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { useStatusDimension } from "@/features/campaigns/hooks/use-status-dimension";
import {
  CAMPAIGN_SOURCES,
  CAMPAIGN_STATUSES,
  toNumber,
  type CampaignSummary,
} from "@/features/campaigns/types";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import { useCan } from "@/features/session/components/can";
import { Link, useRouter } from "@/i18n/navigation";
import { useMe } from "@/lib/api/hooks/use-api";
import { formatDate, formatDateTime } from "@/lib/formatters";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { displayTimeZone } from "@/lib/time-zones";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

const NEWEST_FIRST = { sort: "created", order: "desc" } as const;

export function CampaignsList() {
  const t = useTranslations("campaigns.list");
  const tReview = useTranslations("campaigns.builder.review");
  const tActions = useTranslations("campaigns.actions");
  const tSchedule = useTranslations("campaigns.schedule");
  const locale = useLocale();
  const router = useRouter();
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const canManage = useCan(PERMISSIONS.campaignsManage);
  const lifecycle = useCampaignLifecycle();
  const errorText = useErrorText();
  const [attempt] = useState(() => new AttemptKey());
  const [deleting, setDeleting] = useState<CampaignSummary | null>(null);
  const [copyingId, setCopyingId] = useState<string | null>(null);

  const tableState = useServerTableState({ defaultSort: NEWEST_FIRST.sort });
  const [status, setStatus] = useQueryState(
    "status",
    parseAsString.withDefault(""),
  );
  const [, setAfter] = useQueryState("after", parseAsString.withDefault(""));
  const statusDimension = useStatusDimension({
    value: status,
    onChange: (next) => {
      void setStatus(next || null);
      void setAfter("");
    },
  });

  const query = useCampaigns({
    q: tableState.q || undefined,
    status: status || undefined,
    ...NEWEST_FIRST,
    after: tableState.after || null,
    limit: tableState.pageSize,
  });
  const rows = query.data?.items ?? [];

  async function copyRow(row: CampaignSummary) {
    setCopyingId(row.id);
    try {
      const copied = await lifecycle.copy(
        row.id,
        attempt.next(`copy:${row.id}`),
      );
      attempt.finish();
      showSuccessToast(tActions("copyToast"));
      router.push(campaignRoute(copied.id));
    } catch (error) {
      showErrorToast(errorText(error));
    } finally {
      setCopyingId(null);
    }
  }

  async function confirmDeleteDraft() {
    if (!deleting) return;
    await lifecycle.deleteDraft(deleting.id);
    showSuccessToast(tActions("draftDeletedToast"));
    setDeleting(null);
  }

  const columns: ColumnDef<CampaignSummary, unknown>[] = [
    {
      id: "name",
      header: t("columns.name"),
      cell: ({ row }) => (
        <div className="flex min-w-0 items-center gap-2">
          <Link
            href={campaignRoute(row.original.id)}
            onClick={(event) => event.stopPropagation()}
            className="truncate text-xs font-medium text-foreground hover:underline focus-visible:outline-2 focus-visible:outline-ring"
          >
            {row.original.name}
          </Link>
          {row.original.source === CAMPAIGN_SOURCES.demoSeed ? (
            <span className="inline-flex h-5 shrink-0 items-center rounded-full bg-muted px-2 text-[11px] font-medium text-foreground">
              {t("demoBadge")}
            </span>
          ) : null}
        </div>
      ),
    },
    {
      id: "status",
      header: () => (
        <span className="inline-flex items-center gap-1">
          {t("columns.status")}
          <StatusHint />
        </span>
      ),
      size: 140,
      cell: ({ row }) => <CampaignStatusBadge status={row.original.status} />,
    },
    {
      id: "holdout",
      header: () => (
        <span className="inline-flex items-center gap-1">
          {t("columns.holdout")}
          <HoldoutHint />
        </span>
      ),
      size: 190,
      cell: ({ row }) => (
        <span className="text-xs tabular-nums text-muted-foreground">
          {toNumber(row.original.holdoutShareBps) / 100}%
        </span>
      ),
    },
    {
      id: "targeting",
      header: () => (
        <span className="inline-flex items-center gap-1">
          {t("columns.targeting")}
          <TargetingHint />
        </span>
      ),
      size: 180,
      cell: ({ row }) => {
        const mode = row.original.targetingMode;
        return (
          <span className="text-xs text-muted-foreground">
            {mode === "top_uplift"
              ? tReview("topUplift")
              : mode === "top_rfm"
                ? tReview("topRfm")
                : mode === "top_expected_value"
                  ? tReview("topExpectedValue")
                  : tReview("everyone")}
          </span>
        );
      },
    },
    {
      id: "started",
      header: t("columns.started"),
      size: 170,
      cell: ({ row }) => {
        const { startedAt, status: rowStatus, scheduledAt } = row.original;
        if (startedAt) {
          return (
            <span className="text-xs text-muted-foreground">
              {formatDate(startedAt, locale)}
            </span>
          );
        }
        if (rowStatus === CAMPAIGN_STATUSES.ready && scheduledAt) {
          return (
            <span className="text-xs text-muted-foreground">
              {tSchedule("scheduledFor", {
                date: formatDateTime(scheduledAt, locale, timeZone),
              })}
            </span>
          );
        }
        return <span className="text-xs text-muted-foreground">—</span>;
      },
    },
    ...(canManage
      ? [
          {
            id: "actions",
            header: "",
            size: 80,
            cell: ({ row }) => (
              <div className="flex items-center justify-end gap-1">
                <button
                  type="button"
                  onClick={(event) => {
                    event.stopPropagation();
                    void copyRow(row.original);
                  }}
                  aria-label={`${tActions("copy")}: ${row.original.name}`}
                  title={tActions("copy")}
                  disabled={copyingId === row.original.id}
                  className="flex h-6 w-6 cursor-pointer items-center justify-center rounded-xs text-muted-foreground hover:bg-muted hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <Copy className="h-3.5 w-3.5" />
                </button>
                {row.original.status === CAMPAIGN_STATUSES.draft ? (
                  <button
                    type="button"
                    onClick={(event) => {
                      event.stopPropagation();
                      setDeleting(row.original);
                    }}
                    aria-label={`${tActions("deleteDraft")}: ${row.original.name}`}
                    title={tActions("deleteDraft")}
                    className="flex h-6 w-6 cursor-pointer items-center justify-center rounded-xs text-muted-foreground hover:bg-destructive/10 hover:text-destructive focus-visible:outline-2 focus-visible:outline-ring"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                ) : null}
              </div>
            ),
          } satisfies ColumnDef<CampaignSummary, unknown>,
        ]
      : []),
  ];

  const createButton = canManage ? (
    <Link
      href={ROUTES.campaignNew}
      className={buttonVariants({
        variant: "secondary",
        className: "gap-1.5 px-3 text-xs",
      })}
    >
      <Plus className="h-4 w-4" />
      <span>{t("create")}</span>
    </Link>
  ) : null;

  const filtered = Boolean(tableState.q || status);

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
        onRowClick={(row) => router.push(campaignRoute(row.id))}
        emptyTitle={
          query.isError
            ? t("loadError")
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
            filters={[statusDimension]}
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
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => {
          if (!open) setDeleting(null);
        }}
        title={tActions("confirm.deleteDraft.title")}
        description={tActions("confirm.deleteDraft.description", {
          name: deleting?.name ?? "",
        })}
        confirmLabel={tActions("deleteDraft")}
        onConfirm={confirmDeleteDraft}
        destructive
      />
    </>
  );
}
