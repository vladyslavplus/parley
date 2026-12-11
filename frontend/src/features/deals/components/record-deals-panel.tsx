"use client";

import type { ColumnDef } from "@tanstack/react-table";
import { Plus } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { useState } from "react";

import { DataTable } from "@/components/data-table";
import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { dealRecordRoute } from "@/constants/routes";
import { DealQuickCreateDialog } from "@/features/deals/components/deal-quick-create-dialog";
import { useDeals } from "@/features/deals/hooks/use-deals";
import type { Deal, DealFilters } from "@/features/deals/types";
import { Can } from "@/features/session/components/can";
import { Link, useRouter } from "@/i18n/navigation";
import { formatCurrency } from "@/lib/formatters";
import { cn } from "@/lib/utils";

// The record whose Deals tab lists the deals and prefills new ones.
export type DealsRecordSubject =
  | { kind: "contact"; id: string; name: string | null }
  | { kind: "company"; id: string; name: string | null };

interface Props {
  subject: DealsRecordSubject;
}

function statusClassName(status: string): string {
  if (status === "won") return "bg-success/15 text-success";
  if (status === "lost") return "bg-destructive/15 text-destructive";
  return "bg-muted text-muted-foreground";
}

export function RecordDealsPanel({ subject }: Props) {
  const t = useTranslations("crm.deals.recordPanel");
  const tDeals = useTranslations("crm.deals");
  const tToolbar = useTranslations("crm.deals.toolbar");
  const tRecord = useTranslations("crm.deals.record");
  const locale = useLocale();
  const router = useRouter();
  const [createOpen, setCreateOpen] = useState(false);

  const listFilters: DealFilters =
    subject.kind === "contact"
      ? { contactId: subject.id }
      : { companyId: subject.id };
  const deals = useDeals({
    ...listFilters,
    sort: "created",
    order: "desc",
    limit: LIMITS.recordDealsLimit,
  });

  if (deals.isError && !deals.data) {
    return <Alert>{t("loadFailed")}</Alert>;
  }

  const rows = deals.data?.items ?? [];
  const isTruncated = Boolean(deals.data?.nextCursor);

  const statusLabels: Record<string, string> = {
    open: tToolbar("statusOpen"),
    won: tToolbar("statusWon"),
    lost: tToolbar("statusLost"),
  };

  const columns: ColumnDef<Deal, unknown>[] = [
    {
      id: "title",
      accessorKey: "title",
      header: t("columns.title"),
      enableSorting: false,
      cell: ({ row }) => (
        <Link
          href={dealRecordRoute(row.original.id)}
          className="font-medium text-foreground hover:text-ring hover:underline"
        >
          {row.original.title}
        </Link>
      ),
    },
    {
      id: "stage",
      accessorKey: "stageName",
      header: t("columns.stage"),
      enableSorting: false,
      cell: ({ row }) => (
        <span className="text-xs text-muted-foreground">
          {row.original.stageName}
        </span>
      ),
    },
    {
      id: "amount",
      accessorKey: "amount",
      header: tRecord("fields.amount"),
      enableSorting: false,
      cell: ({ row }) => (
        <span className="text-xs font-medium tabular-nums text-foreground whitespace-nowrap">
          {formatCurrency(
            Number(row.original.amount),
            row.original.currency,
            locale,
          )}
        </span>
      ),
    },
    {
      id: "owner",
      accessorKey: "ownerUserId",
      header: t("columns.owner"),
      enableSorting: false,
      cell: ({ row }) => (
        <span className="text-xs text-muted-foreground">
          {row.original.ownerDisplayName ??
            row.original.ownerEmail ??
            tRecord("fields.unassigned")}
        </span>
      ),
    },
    {
      id: "status",
      accessorKey: "status",
      header: t("columns.status"),
      enableSorting: false,
      cell: ({ row }) => (
        <span
          className={cn(
            "inline-flex items-center rounded-xs px-1.5 py-0.5 text-[11px] font-medium",
            statusClassName(row.original.status),
          )}
        >
          {statusLabels[row.original.status] ?? row.original.status}
        </span>
      ),
    },
  ];

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h3 className="text-sm font-semibold text-foreground">{t("title")}</h3>
        <Can permission={PERMISSIONS.dealsWrite}>
          <Button
            type="button"
            onClick={() => setCreateOpen(true)}
            className="gap-1.5 px-3 text-xs"
          >
            <Plus className="h-3.5 w-3.5" />
            <span>{tDeals("toolbar.newDeal")}</span>
          </Button>
        </Can>
      </div>

      <DataTable
        data={rows}
        columns={columns}
        getRowId={(row) => row.id}
        loading={deals.isPending && !deals.data}
        isFetching={deals.isFetching}
        hideToolbar
        emptyTitle={t("empty")}
        emptyDescription={t("emptyDescription")}
      />

      {isTruncated ? (
        <p className="text-xs text-muted-foreground">
          {t("truncated", { count: rows.length })}
        </p>
      ) : null}

      <Can permission={PERMISSIONS.dealsWrite}>
        <DealQuickCreateDialog
          open={createOpen}
          onOpenChange={setCreateOpen}
          onCreated={(id) => router.push(dealRecordRoute(id))}
          defaultCompany={
            subject.kind === "company"
              ? { id: subject.id, name: subject.name }
              : undefined
          }
          defaultContact={
            subject.kind === "contact"
              ? { id: subject.id, name: subject.name }
              : undefined
          }
        />
      </Can>
    </div>
  );
}
