"use client";

import type { ColumnDef, VisibilityState } from "@tanstack/react-table";
import { Download, Gem, Layers, Upload } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { parseAsString, useQueryState } from "nuqs";
import { useState } from "react";

import {
  hiddenColumnsFromVisibility,
  visibilityFromHiddenColumns,
  type TableDensity,
} from "@/components/data-table";
import { Alert } from "@/components/ui/alert";
import { Button, buttonVariants } from "@/components/ui/button";
import { useStaticFilter } from "@/components/filters/use-static-filter";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import {
  companyRecordRoute,
  contactRecordRoute,
  ROUTES,
} from "@/constants/routes";
import { toNumber } from "@/features/campaigns/types";
import { ContactExportDialog } from "@/features/crm/components/contact-export-dialog";
import { ContactPreviewDrawer } from "@/features/crm/components/contact-preview-drawer";
import { ContactQuickCreateDialog } from "@/features/crm/components/contact-quick-create-dialog";
import { CrmRecordListView } from "@/features/crm/components/crm-record-list-view";
import { CrmTagBadge } from "@/features/crm/components/crm-tag-badge";
import { SavedViewsMenu } from "@/features/crm/components/saved-views-menu";
import { useSegmentMembers } from "@/features/campaigns/hooks/use-segment-members";
import { useContactCreateParam } from "@/features/crm/hooks/use-contact-create-param";
import { useContacts } from "@/features/crm/hooks/use-contacts";
import { useCrmListState } from "@/features/crm/hooks/use-crm-list-state";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import {
  useOwnerDimension,
  useTagDimension,
} from "@/features/crm/filters/use-filter-dimensions";
import { useTags } from "@/features/crm/hooks/use-tags";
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
import {
  ClvSegmentBadge,
  RfmSegmentBadge,
} from "@/features/insights/components/segment-badge";
import {
  CLV_SEGMENT_CODES,
  SEGMENT_CODES,
  clvSegmentLabelKey,
  segmentLabelKey,
} from "@/features/insights/lib/codes";
import {
  BULK_TAG_MODES,
  type BulkTagMode,
  type Contact,
} from "@/features/crm/types";
import { Can, useCan } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { formatCurrency, formatDate, formatNumber } from "@/lib/formatters";
import { toApiError } from "@/lib/errors";

const CONTACTS_VIEW_SORT_FIELDS = ["name", "created"] as const;

const CONTACTS_DEFAULT_VIEW_STATE: SavedTableViewState = {
  filters: {},
  sort: "name",
  order: "asc",
  pageSize: LIMITS.defaultTablePageSize,
  density: "compact",
  hiddenColumns: [],
};

export function ContactsListView() {
  const t = useTranslations("crm.contacts");
  const tCrm = useTranslations("crm");
  const tInsights = useTranslations("insights");
  const tTable = useTranslations("table");
  const locale = useLocale();

  const list = useCrmListState();
  const [tagId, setTagId] = useQueryState(
    "tagId",
    parseAsString.withDefault(""),
  );
  const [ownerUserId, setOwnerUserId] = useQueryState(
    "ownerUserId",
    parseAsString.withDefault(""),
  );
  const [segment, setSegment] = useQueryState(
    "segment",
    parseAsString.withDefault(""),
  );
  const [clvSegment, setClvSegment] = useQueryState(
    "clvSegment",
    parseAsString.withDefault(""),
  );
  const canViewClvValue = useCan(PERMISSIONS.insightsMlView);

  const [quickCreateOpen, setQuickCreateOpen] = useContactCreateParam();
  const [exportDialogOpen, setExportDialogOpen] = useState(false);
  const [density, setDensity] = useState<TableDensity>("compact");
  const [columnVisibility, setColumnVisibility] = useState<VisibilityState>({});

  const contactsQuery = useContacts({
    q: list.q || undefined,
    sort: list.sort || undefined,
    order: list.order || undefined,
    tagId: tagId || undefined,
    ownerUserId: ownerUserId || undefined,
    segment: segment || undefined,
    clvSegment: clvSegment || undefined,
    after: list.paging.after || undefined,
    limit: list.paging.pageSize,
  });

  // A segment the server refuses comes back as a 400: too large to filter
  // (its own code), unavailable for scoring, or unknown (a validation error on
  // the field, which the server names in PascalCase, so the match ignores case).
  const segmentRejection = contactsQuery.isError
    ? segmentRejectionKey(toApiError(contactsQuery.error))
    : null;

  function segmentRejectionKey(
    error: ReturnType<typeof toApiError>,
  ):
    | "segmentTooLarge"
    | "segmentFilterRejected"
    | "clvSegmentNotAvailable"
    | "clvSegmentFilterRejected"
    | null {
    if (error.code === ERROR_CODES.contactsSegmentTooLarge) {
      return "segmentTooLarge";
    }
    if (error.code === ERROR_CODES.segmentClvNotAvailable) {
      return "clvSegmentNotAvailable";
    }
    const hasField = (name: string) =>
      Object.keys(error.fieldErrors).some(
        (field) => field.toLowerCase() === name,
      );
    if (hasField("segment")) return "segmentFilterRejected";
    if (hasField("clvsegment")) return "clvSegmentFilterRejected";
    return null;
  }

  const tagsQuery = useTags();
  const {
    bulkAssignContactOwner,
    bulkDeleteContacts,
    restoreContact,
    bulkAttachContactTags,
    bulkDetachContactTags,
  } = useCrmMutations();
  const { addSegmentMembers } = useSegmentMembers();

  const tags = tagsQuery.data?.items ?? [];
  const tagMap = new Map(tags.map((tg) => [tg.id, tg]));

  const tagDimension = useTagDimension({
    value: tagId,
    onChange: (value) => {
      void setTagId(value);
      list.paging.resetPaging();
    },
  });
  const ownerDimension = useOwnerDimension({
    value: ownerUserId,
    onChange: (value) => {
      void setOwnerUserId(value);
      list.paging.resetPaging();
    },
  });

  const segmentFilter = useStaticFilter({
    key: "segment",
    label: t("columns.segment"),
    icon: Layers,
    value: segment,
    onChange: (value) => {
      void setSegment(value);
      list.paging.resetPaging();
    },
    options: SEGMENT_CODES.map((code) => ({
      id: code,
      label: segmentText(code) ?? code,
    })),
    searchPlaceholder: tInsights("filters.searchSegments"),
    emptyLabel: tInsights("filters.noSegments"),
  });

  const clvSegmentFilter = useStaticFilter({
    key: "clvSegment",
    label: t("columns.clvSegment"),
    icon: Gem,
    value: clvSegment,
    onChange: (value) => {
      void setClvSegment(value);
      list.paging.resetPaging();
    },
    options: CLV_SEGMENT_CODES.map((code) => ({
      id: code,
      label: clvSegmentText(code) ?? code,
    })),
    searchPlaceholder: tInsights("filters.searchClvSegments"),
    emptyLabel: tInsights("filters.noSegments"),
  });

  function segmentText(code: string): string | null {
    const key = segmentLabelKey(code);
    return key ? tInsights(key) : null;
  }

  function clvSegmentText(code: string): string | null {
    const key = clvSegmentLabelKey(code);
    return key ? tInsights(key) : null;
  }

  const columns: ColumnDef<Contact, unknown>[] = [
    {
      id: "select",
      size: 48,
      header: ({ table }) => (
        <input
          type="checkbox"
          checked={table.getIsAllPageRowsSelected()}
          onChange={(e) => table.toggleAllPageRowsSelected(e.target.checked)}
          aria-label={tTable("selection.selectAll")}
          className="h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
        />
      ),
      cell: ({ row }) => (
        <input
          type="checkbox"
          checked={row.getIsSelected()}
          onChange={(e) => row.toggleSelected(e.target.checked)}
          aria-label={tTable("selection.selectRow")}
          className="h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
        />
      ),
      enableSorting: false,
      enableHiding: false,
    },
    {
      id: "name",
      accessorFn: (row) => `${row.firstName} ${row.lastName ?? ""}`.trim(),
      header: t("columns.name"),
      enableSorting: true,
      cell: ({ row }) => {
        const contact = row.original;
        const fullName =
          `${contact.firstName} ${contact.lastName ?? ""}`.trim();
        return (
          <div className="flex flex-col">
            <Link
              href={contactRecordRoute(contact.id)}
              onClick={(e) => e.stopPropagation()}
              className="font-medium text-foreground hover:underline text-xs"
            >
              {fullName}
            </Link>
            {contact.jobTitle && (
              <span className="text-[11px] text-muted-foreground truncate">
                {contact.jobTitle}
              </span>
            )}
          </div>
        );
      },
    },
    {
      id: "email",
      size: 230,
      accessorKey: "email",
      header: t("columns.email"),
      enableSorting: false,
      cell: ({ row }) =>
        row.original.email ? (
          <span className="text-xs font-mono text-muted-foreground truncate">
            {row.original.email}
          </span>
        ) : (
          <span className="text-muted-foreground/40">—</span>
        ),
    },
    {
      id: "phone",
      size: 170,
      accessorKey: "phone",
      header: t("columns.phone"),
      enableSorting: false,
      cell: ({ row }) =>
        row.original.phone ? (
          <span className="text-xs font-mono text-muted-foreground truncate">
            {row.original.phone}
          </span>
        ) : (
          <span className="text-muted-foreground/40">—</span>
        ),
    },
    {
      id: "company",
      size: 170,
      header: t("columns.company"),
      enableSorting: false,
      cell: ({ row }) => {
        const companyName = row.original.companyName;
        const companyId = row.original.companyId;
        if (!companyName && !companyId)
          return <span className="text-muted-foreground/40">—</span>;
        if (companyId) {
          return (
            <Link
              href={companyRecordRoute(companyId)}
              onClick={(e) => e.stopPropagation()}
              className="text-xs font-medium text-info hover:underline truncate"
            >
              {companyName || t("record.fields.linkedCompany")}
            </Link>
          );
        }
        return (
          <span className="text-xs text-foreground truncate">
            {companyName}
          </span>
        );
      },
    },
    {
      id: "owner",
      size: 140,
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
      id: "tags",
      size: 110,
      header: t("columns.tags"),
      enableSorting: false,
      cell: ({ row }) => {
        const tagIds = row.original.tagIds ?? [];
        if (tagIds.length === 0)
          return <span className="text-muted-foreground/40">—</span>;
        const contactTags = tagIds
          .map((id) => tagMap.get(id))
          .filter(Boolean)
          .slice(0, 3);
        return (
          <div className="flex flex-wrap items-center gap-1">
            {contactTags.map((tg) =>
              tg ? (
                <CrmTagBadge
                  key={tg.id}
                  name={tg.name}
                  colorIndex={tg.colorIndex}
                />
              ) : null,
            )}
            {tagIds.length > 3 && (
              <span className="text-[10px] text-muted-foreground">
                +{tagIds.length - 3}
              </span>
            )}
          </div>
        );
      },
    },
    {
      id: "segment",
      size: 110,
      header: t("columns.segment"),
      enableSorting: false,
      cell: ({ row }) => {
        const code = row.original.segment;
        if (!code) {
          return (
            <span className="text-xs text-muted-foreground">
              {t("segmentNotCalculated")}
            </span>
          );
        }
        return <RfmSegmentBadge code={code} />;
      },
    },
    {
      id: "clvSegment",
      size: 150,
      header: t("columns.clvSegment"),
      enableSorting: false,
      cell: ({ row }) => {
        const code = row.original.clvSegment;
        if (!code) {
          return <span className="text-xs text-muted-foreground">—</span>;
        }
        return <ClvSegmentBadge code={code} />;
      },
    },
    {
      id: "created",
      size: 110,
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

  if (canViewClvValue) {
    columns.push({
      id: "clvValue",
      size: 130,
      header: t("columns.clvValue"),
      enableSorting: false,
      cell: ({ row }) => {
        const value = row.original.clvValue;
        if (value === null || value === undefined) {
          return <span className="text-xs text-muted-foreground/40">—</span>;
        }
        const currency = row.original.clvCurrency;
        const amount = toNumber(value);
        return (
          <span className="text-xs tabular-nums text-muted-foreground">
            {currency
              ? formatCurrency(amount, currency, locale)
              : formatNumber(amount, locale, {
                  minimumFractionDigits: 2,
                  maximumFractionDigits: 2,
                })}
          </span>
        );
      },
    });
  }

  const viewState: SavedTableViewState = {
    filters: {
      q: list.q,
      tagId,
      ownerUserId,
      segment,
      clvSegment,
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
    void setTagId(savedViewFilter(state, "tagId"));
    void setOwnerUserId(savedViewFilter(state, "ownerUserId"));
    void setSegment(savedViewFilter(state, "segment"));
    void setClvSegment(savedViewFilter(state, "clvSegment"));
    void list.setSort(savedViewSort(state, CONTACTS_VIEW_SORT_FIELDS, "name"));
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
    void setTagId("");
    void setOwnerUserId("");
    void setSegment("");
    void setClvSegment("");
    list.paging.setPageSize(LIMITS.defaultTablePageSize);
    list.paging.resetPaging();
    setDensity("compact");
    setColumnVisibility({});
  }

  return (
    <CrmRecordListView<Contact>
      namespace="crm.contacts"
      list={list}
      query={contactsQuery}
      columns={columns}
      filters={[tagDimension, ownerDimension, segmentFilter, clvSegmentFilter]}
      density={density}
      onDensityChange={setDensity}
      columnVisibility={columnVisibility}
      onColumnVisibilityChange={setColumnVisibility}
      filtersActive={Boolean(tagId || ownerUserId || segment || clvSegment)}
      onResetFilters={() => {
        void setTagId("");
        void setOwnerUserId("");
        void setSegment("");
        void setClvSegment("");
      }}
      createPermission={PERMISSIONS.contactsWrite}
      onCreate={() => setQuickCreateOpen(true)}
      toolbarActions={
        <>
          <SavedViewsMenu
            tableKey={SAVED_VIEW_TABLES.contacts}
            currentState={viewState}
            isModified={
              !savedViewStatesEqual(viewState, CONTACTS_DEFAULT_VIEW_STATE)
            }
            onApply={applySavedView}
            onReset={resetTableView}
          />
          <Can permission={PERMISSIONS.contactsWrite}>
            <Link
              href={ROUTES.contactsImport}
              className={buttonVariants({
                variant: "secondary",
                className: "gap-1.5 px-2.5 text-xs",
              })}
            >
              <Upload className="h-3.5 w-3.5 text-muted-foreground" />
              <span>{tCrm("import.button")}</span>
            </Link>
          </Can>
          <Can permission={PERMISSIONS.contactsExport}>
            <Button
              variant="secondary"
              onClick={() => setExportDialogOpen(true)}
              className="gap-1.5 px-2.5 text-xs"
            >
              <Download className="h-3.5 w-3.5 text-muted-foreground" />
              <span>{tCrm("export.button")}</span>
            </Button>
          </Can>
        </>
      }
      notice={
        <>
          {segmentRejection ? (
            <Alert tone="warning">{t(segmentRejection)}</Alert>
          ) : null}
          <p className="text-xs text-muted-foreground">
            {tInsights("filters.help")}
          </p>
        </>
      }
      bulk={{
        writePermission: PERMISSIONS.contactsWrite,
        deletePermission: PERMISSIONS.contactsDelete,
        assignOwner: bulkAssignContactOwner,
        deleteRecords: bulkDeleteContacts,
        restoreRecord: restoreContact,
        tagContacts: async (
          ids: string[],
          mode: BulkTagMode,
          tagIds: string[],
        ) => {
          if (mode === BULK_TAG_MODES.add) {
            await bulkAttachContactTags(ids, tagIds);
          } else {
            await bulkDetachContactTags(ids, tagIds);
          }
        },
        addToSegment: async (
          ids: string[],
          segmentId: string,
          segmentName: string,
          idempotencyKey: string,
        ) => {
          const result = await addSegmentMembers(
            segmentId,
            ids,
            idempotencyKey,
          );
          return toNumber(result?.changedCount);
        },
      }}
      renderPreview={({ record, open, onOpenChange }) => (
        <ContactPreviewDrawer
          contact={record}
          open={open}
          onOpenChange={onOpenChange}
        />
      )}
      dialogs={
        <>
          <ContactQuickCreateDialog
            open={quickCreateOpen}
            onOpenChange={setQuickCreateOpen}
          />
          <ContactExportDialog
            open={exportDialogOpen}
            onOpenChange={setExportDialogOpen}
            filters={{
              q: list.q || undefined,
              tagId: tagId || undefined,
              ownerUserId: ownerUserId || undefined,
            }}
          />
        </>
      }
    />
  );
}
