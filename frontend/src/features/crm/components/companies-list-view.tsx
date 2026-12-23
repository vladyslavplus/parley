"use client";

import type { ColumnDef, VisibilityState } from "@tanstack/react-table";
import { ExternalLink } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { parseAsString, useQueryState } from "nuqs";
import { useState } from "react";

import {
  hiddenColumnsFromVisibility,
  visibilityFromHiddenColumns,
  type TableDensity,
} from "@/components/data-table";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { companyRecordRoute } from "@/constants/routes";
import { CompanyPreviewDrawer } from "@/features/crm/components/company-preview-drawer";
import { CompanyQuickCreateDialog } from "@/features/crm/components/company-quick-create-dialog";
import { CrmRecordListView } from "@/features/crm/components/crm-record-list-view";
import { SavedViewsMenu } from "@/features/crm/components/saved-views-menu";
import { useOwnerDimension } from "@/features/crm/filters/use-filter-dimensions";
import { useCompanies } from "@/features/crm/hooks/use-companies";
import { useCrmListState } from "@/features/crm/hooks/use-crm-list-state";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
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
import type { Company } from "@/features/crm/types";
import { Link } from "@/i18n/navigation";
import { formatDate } from "@/lib/formatters";

const COMPANIES_VIEW_SORT_FIELDS = ["name", "created"] as const;

const COMPANIES_DEFAULT_VIEW_STATE: SavedTableViewState = {
  filters: {},
  sort: "name",
  order: "asc",
  pageSize: LIMITS.defaultTablePageSize,
  density: "compact",
  hiddenColumns: [],
};

export function CompaniesListView() {
  const t = useTranslations("crm.companies");
  const tCrm = useTranslations("crm");
  const locale = useLocale();

  const list = useCrmListState();
  const [ownerUserId, setOwnerUserId] = useQueryState(
    "ownerUserId",
    parseAsString.withDefault(""),
  );
  const [quickCreateOpen, setQuickCreateOpen] = useState(false);
  const [density, setDensity] = useState<TableDensity>("compact");
  const [columnVisibility, setColumnVisibility] = useState<VisibilityState>({});

  const companiesQuery = useCompanies({
    q: list.q || undefined,
    sort: list.sort || undefined,
    order: list.order || undefined,
    ownerUserId: ownerUserId || undefined,
    after: list.paging.after || undefined,
    limit: list.paging.pageSize,
  });

  const { bulkAssignCompanyOwner, bulkDeleteCompanies, restoreCompany } =
    useCrmMutations();

  const companies = companiesQuery.data?.items ?? [];

  const ownerDimension = useOwnerDimension({
    value: ownerUserId,
    onChange: (value) => {
      void setOwnerUserId(value);
      list.paging.resetPaging();
    },
  });

  const columns: ColumnDef<Company, unknown>[] = [
    {
      id: "select",
      size: 48,
      header: ({ table }) => (
        <input
          type="checkbox"
          checked={table.getIsAllPageRowsSelected()}
          onChange={(e) => table.toggleAllPageRowsSelected(e.target.checked)}
          aria-label={tCrm("table.pageCount", { count: companies.length })}
          className="h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
        />
      ),
      cell: ({ row }) => (
        <input
          type="checkbox"
          checked={row.getIsSelected()}
          onChange={(e) => row.toggleSelected(e.target.checked)}
          aria-label={row.original.name}
          className="h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
        />
      ),
      enableSorting: false,
      enableHiding: false,
    },
    {
      id: "name",
      accessorKey: "name",
      header: t("columns.name"),
      enableSorting: true,
      cell: ({ row }) => {
        const company = row.original;
        return (
          <Link
            href={companyRecordRoute(company.id)}
            onClick={(e) => e.stopPropagation()}
            className="font-medium text-foreground hover:underline truncate text-xs"
          >
            {company.name}
          </Link>
        );
      },
    },
    {
      id: "domain",
      size: 170,
      accessorKey: "domain",
      header: t("columns.domain"),
      enableSorting: false,
      cell: ({ row }) => {
        const domain = row.original.domain;
        if (!domain) return <span className="text-muted-foreground/40">—</span>;
        const websiteUrl = domain.startsWith("http")
          ? domain
          : `https://${domain}`;
        return (
          <div className="flex items-center gap-1.5">
            <span className="text-xs text-muted-foreground truncate">
              {domain}
            </span>
            <a
              href={websiteUrl}
              target="_blank"
              rel="noreferrer"
              onClick={(e) => e.stopPropagation()}
              className="text-muted-foreground hover:text-foreground"
              aria-label={t("preview.visitWebsite")}
            >
              <ExternalLink className="h-3 w-3" />
            </a>
          </div>
        );
      },
    },
    {
      id: "country",
      size: 120,
      accessorKey: "country",
      header: t("columns.country"),
      enableSorting: false,
      cell: ({ row }) =>
        row.original.country ? (
          <span className="text-xs font-mono uppercase text-muted-foreground">
            {row.original.country}
          </span>
        ) : (
          <span className="text-muted-foreground/40">—</span>
        ),
    },
    {
      id: "industry",
      size: 150,
      accessorKey: "industry",
      header: t("columns.industry"),
      enableSorting: false,
      cell: ({ row }) =>
        row.original.industry ? (
          <span className="text-xs text-muted-foreground truncate">
            {row.original.industry}
          </span>
        ) : (
          <span className="text-muted-foreground/40">—</span>
        ),
    },
    {
      id: "owner",
      size: 170,
      header: t("columns.owner"),
      enableSorting: false,
      cell: ({ row }) => {
        const ownerName =
          row.original.ownerDisplayName ?? row.original.ownerEmail;
        if (!ownerName)
          return <span className="text-muted-foreground/40">—</span>;
        return (
          <span className="text-xs text-muted-foreground truncate">
            {ownerName}
          </span>
        );
      },
    },
    {
      id: "created",
      size: 130,
      accessorKey: "createdAt",
      header: t("columns.created"),
      enableSorting: true,
      cell: ({ row }) => (
        <span className="text-xs text-muted-foreground whitespace-nowrap">
          {formatDate(row.original.createdAt ?? "", locale)}
        </span>
      ),
    },
  ];

  const viewState: SavedTableViewState = {
    filters: {
      q: list.q,
      ownerUserId,
    },
    sort: list.sort || "name",
    order: list.order,
    pageSize: list.paging.pageSize,
    density,
    hiddenColumns: hiddenColumnsFromVisibility(columnVisibility),
  };

  function applySavedView(state: SavedTableViewState) {
    const nextQ = savedViewFilter(state, "q");
    list.setSearchInput(nextQ);
    void list.setQ(nextQ);
    void setOwnerUserId(savedViewFilter(state, "ownerUserId"));
    void list.setSort(savedViewSort(state, COMPANIES_VIEW_SORT_FIELDS, "name"));
    void list.setOrder(savedViewOrder(state, "asc"));
    list.paging.setPageSize(savedViewPageSize(state));
    list.paging.resetPaging();
    setDensity(savedViewDensity(state, "compact"));
    setColumnVisibility(visibilityFromHiddenColumns(state.hiddenColumns));
  }

  function resetTableView() {
    list.clearSearch();
    void list.setSort("name");
    void list.setOrder("asc");
    void setOwnerUserId("");
    list.paging.setPageSize(LIMITS.defaultTablePageSize);
    list.paging.resetPaging();
    setDensity("compact");
    setColumnVisibility({});
  }

  return (
    <CrmRecordListView<Company>
      namespace="crm.companies"
      list={list}
      query={companiesQuery}
      columns={columns}
      filters={[ownerDimension]}
      density={density}
      onDensityChange={setDensity}
      columnVisibility={columnVisibility}
      onColumnVisibilityChange={setColumnVisibility}
      filtersActive={Boolean(ownerUserId)}
      onResetFilters={() => {
        void setOwnerUserId("");
      }}
      createPermission={PERMISSIONS.companiesWrite}
      onCreate={() => setQuickCreateOpen(true)}
      toolbarActions={
        <SavedViewsMenu
          tableKey={SAVED_VIEW_TABLES.companies}
          currentState={viewState}
          isModified={
            !savedViewStatesEqual(viewState, COMPANIES_DEFAULT_VIEW_STATE)
          }
          onApply={applySavedView}
          onReset={resetTableView}
        />
      }
      bulk={{
        writePermission: PERMISSIONS.companiesWrite,
        deletePermission: PERMISSIONS.companiesDelete,
        assignOwner: bulkAssignCompanyOwner,
        deleteRecords: bulkDeleteCompanies,
        restoreRecord: restoreCompany,
      }}
      renderPreview={({ record, open, onOpenChange }) => (
        <CompanyPreviewDrawer
          company={record}
          open={open}
          onOpenChange={onOpenChange}
        />
      )}
      dialogs={
        <CompanyQuickCreateDialog
          open={quickCreateOpen}
          onOpenChange={setQuickCreateOpen}
        />
      }
    />
  );
}
