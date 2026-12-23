"use client";

import type { VisibilityState } from "@tanstack/react-table";
import { Plus, Shapes } from "lucide-react";
import { useTranslations } from "next-intl";
import { parseAsString, parseAsStringLiteral, useQueryState } from "nuqs";
import { useState } from "react";

import {
  hiddenColumnsFromVisibility,
  visibilityFromHiddenColumns,
  type TableDensity,
} from "@/components/data-table";
import { DataTableColumnsMenu } from "@/components/data-table/data-table-columns-menu";
import { DataTableDensityToggle } from "@/components/data-table/data-table-density-toggle";
import { DataTableSearchFilterBar } from "@/components/data-table/data-table-search-filter-bar";
import { TableProgressBar } from "@/components/data-table/table-progress-bar";
import { useServerTableState } from "@/components/data-table/use-server-table-state";
import { Button } from "@/components/ui/button";
import {
  SegmentedControl,
  type SegmentedOption,
} from "@/components/ui/segmented-control";
import { useStaticFilter } from "@/components/filters/use-static-filter";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { KeysetPagination } from "@/features/crm/components/keyset-pagination";
import { useOwnerDimension } from "@/features/crm/filters/use-filter-dimensions";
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
import { TaskModal } from "@/features/tasks/components/task-modal";
import { TasksTable } from "@/features/tasks/components/tasks-table";
import {
  useMyTasks,
  useOverdueTasksCount,
  useTasks,
} from "@/features/tasks/hooks/use-tasks";
import {
  TASK_TYPES,
  TASK_TYPE_LABEL_KEYS,
  isTaskType,
} from "@/features/tasks/lib/task-types";
import { overdueBadgeText } from "@/features/tasks/lib/overdue-badge";
import { Can, useCan } from "@/features/session/components/can";
import { cn } from "@/lib/utils";

const TASK_STATUSES = ["all", "open", "completed", "overdue"] as const;
type TaskStatusFilter = (typeof TASK_STATUSES)[number];

const TASK_TABS = ["mine", "all"] as const;
type TaskTab = (typeof TASK_TABS)[number];

const TASK_SORTS = ["due", "title", "created"] as const;

const TASKS_DEFAULT_VIEW_STATE: SavedTableViewState = {
  filters: { tab: "mine", status: "open" },
  sort: "due",
  order: "asc",
  pageSize: LIMITS.defaultTablePageSize,
  density: "compact",
  hiddenColumns: [],
};

function taskStatusFromFilter(value: string): TaskStatusFilter {
  return (TASK_STATUSES as readonly string[]).includes(value)
    ? (value as TaskStatusFilter)
    : "open";
}

export function TasksListView() {
  const t = useTranslations("crm.tasks");
  const canReadAll = useCan(PERMISSIONS.tasksRead);

  const [tab, setTab] = useQueryState(
    "tab",
    parseAsStringLiteral(TASK_TABS).withDefault("mine"),
  );
  const [status, setStatus] = useQueryState(
    "status",
    parseAsStringLiteral(TASK_STATUSES).withDefault("open"),
  );
  const [assigneeUserId, setAssigneeUserId] = useQueryState(
    "assigneeUserId",
    parseAsString.withDefault(""),
  );

  const [typeParam, setTypeParam] = useQueryState(
    "type",
    parseAsString.withDefault(""),
  );
  const type = isTaskType(typeParam) ? typeParam : undefined;

  const tableState = useServerTableState({
    defaultSort: "due",
    defaultOrder: "asc",
    allowedSorts: TASK_SORTS,
  });

  const [createModalOpen, setCreateModalOpen] = useState(false);
  const [density, setDensity] = useState<TableDensity>("compact");
  const [columnVisibility, setColumnVisibility] = useState<VisibilityState>({});

  const isMine = tab === "mine";

  const assigneeDimension = useOwnerDimension({
    value: assigneeUserId,
    label: t("table.assignee"),
    onChange: (value) => {
      void setAssigneeUserId(value);
      tableState.resetPaging();
    },
  });

  const typeDimension = useStaticFilter({
    key: "type",
    label: t("typeFilter.label"),
    icon: Shapes,
    value: type ?? "",
    onChange: (value) => {
      void setTypeParam(value);
      tableState.resetPaging();
    },
    options: TASK_TYPES.map((code) => ({
      id: code,
      label: t(TASK_TYPE_LABEL_KEYS[code]),
    })),
    searchPlaceholder: t("typeFilter.placeholder"),
    emptyLabel: t("typeFilter.empty"),
  });

  const queryFilters = {
    after: tableState.after,
    limit: tableState.pageSize,
    q: tableState.q || undefined,
    status: status === "all" ? undefined : status,
    type,
    assigneeUserId: !isMine ? assigneeUserId || undefined : undefined,
    sort: (tableState.sort as "due" | "title" | "created") || "due",
    order: tableState.order,
  };

  const myTasksQuery = useMyTasks(queryFilters, { enabled: isMine });
  const allTasksQuery = useTasks(queryFilters, {
    enabled: !isMine && canReadAll,
  });

  const activeQuery = isMine ? myTasksQuery : allTasksQuery;
  const tasks = activeQuery.data?.items ?? [];

  const hasActiveFilters = Boolean(
    tableState.q ||
    tableState.after ||
    status !== "open" ||
    type !== undefined ||
    (!isMine && assigneeUserId),
  );

  function handleResetFilters() {
    tableState.resetAll(() => {
      void setStatus("open");
      void setAssigneeUserId("");
      void setTypeParam("");
    });
  }

  function handleTabChange(nextTab: TaskTab) {
    if (nextTab === tab) return;
    void setTab(nextTab);
    tableState.resetPaging();
  }

  // The count follows the list: the same tab and the same search and assignee,
  // without the status, sort and paging.
  const overdueCount = useOverdueTasksCount({
    scope: isMine ? "mine" : "all",
    filters: {
      q: tableState.q,
      assigneeUserId: isMine ? undefined : assigneeUserId,
      type,
    },
    enabled: isMine || canReadAll,
  });
  const overdueLabel =
    overdueCount.data === undefined
      ? t("status.overdue")
      : t("status.overdueCount", {
          count: overdueBadgeText(overdueCount.data),
        });

  const viewState: SavedTableViewState = {
    filters: {
      q: tableState.q,
      tab,
      status,
      assigneeUserId: isMine ? "" : assigneeUserId,
      type: type ?? "",
    },
    sort: tableState.sort || "due",
    order: tableState.order,
    pageSize: tableState.pageSize,
    density,
    hiddenColumns: hiddenColumnsFromVisibility(columnVisibility),
  };

  function applySavedView(state: SavedTableViewState) {
    const nextQ = savedViewFilter(state, "q");
    tableState.setSearchInput(nextQ);
    void tableState.setQ(nextQ);
    void setTab(savedViewFilter(state, "tab") === "all" ? "all" : "mine");
    void setStatus(taskStatusFromFilter(savedViewFilter(state, "status")));
    void setAssigneeUserId(savedViewFilter(state, "assigneeUserId"));
    const nextType = savedViewFilter(state, "type");
    void setTypeParam(isTaskType(nextType) ? nextType : "");
    tableState.setSort(savedViewSort(state, TASK_SORTS, "due"));
    tableState.setOrder(savedViewOrder(state, "asc"));
    tableState.setPageSize(savedViewPageSize(state));
    tableState.resetPaging();
    setDensity(savedViewDensity(state, "compact"));
    setColumnVisibility(visibilityFromHiddenColumns(state.hiddenColumns));
  }

  function resetTableView() {
    tableState.resetAll(
      () => {
        void setTab("mine");
        void setStatus("open");
        void setAssigneeUserId("");
        void setTypeParam("");
      },
      { sort: "due", order: "asc" },
    );
    tableState.setPageSize(LIMITS.defaultTablePageSize);
    tableState.resetPaging();
    setDensity("compact");
    setColumnVisibility({});
  }

  const statusOptions: SegmentedOption<TaskStatusFilter>[] = [
    { value: "open", label: t("status.open") },
    { value: "overdue", label: overdueLabel },
    { value: "completed", label: t("status.completed") },
    { value: "all", label: t("status.all") },
  ];

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-bold tracking-tight text-foreground">
            {t("title")}
          </h1>
          <p className="text-xs text-muted-foreground mt-0.5">
            {t("subtitle")}
          </p>
        </div>

        <Can permission={PERMISSIONS.tasksWrite}>
          <Button
            type="button"
            onClick={() => setCreateModalOpen(true)}
            className="text-xs"
          >
            <Plus className="h-4 w-4" />
            <span>{t("newTask")}</span>
          </Button>
        </Can>
      </div>

      {/* Tabs */}
      {canReadAll && (
        <div className="flex border-b border-border">
          <button
            type="button"
            onClick={() => handleTabChange("mine")}
            className={cn(
              "pb-2.5 px-3 text-xs font-semibold transition-colors border-b-2 -mb-px",
              tab === "mine"
                ? "border-primary text-foreground"
                : "border-transparent text-muted-foreground hover:text-foreground",
            )}
          >
            {t("tabs.mine")}
          </button>
          <button
            type="button"
            onClick={() => handleTabChange("all")}
            className={cn(
              "pb-2.5 px-3 text-xs font-semibold transition-colors border-b-2 -mb-px",
              tab === "all"
                ? "border-primary text-foreground"
                : "border-transparent text-muted-foreground hover:text-foreground",
            )}
          >
            {t("tabs.all")}
          </button>
        </div>
      )}

      <TableProgressBar active={activeQuery.isFetching} />

      {/* Table */}
      <TasksTable
        tasks={tasks}
        isLoading={activeQuery.isPending && !activeQuery.data}
        isFetching={activeQuery.isFetching}
        sorting={tableState.sorting}
        onSortingChange={tableState.onSortingChange}
        density={density}
        onDensityChange={setDensity}
        columnVisibility={columnVisibility}
        onColumnVisibilityChange={setColumnVisibility}
        toolbar={
          <DataTableSearchFilterBar
            searchInput={tableState.searchInput}
            onSearchInputChange={tableState.setSearchInput}
            onClearSearch={tableState.clearSearch}
            searchPlaceholder={t("searchPlaceholder")}
            filters={
              isMine ? [typeDimension] : [assigneeDimension, typeDimension]
            }
            hasActiveFilters={hasActiveFilters}
            onResetFilters={handleResetFilters}
            actions={
              <>
                <SavedViewsMenu
                  tableKey={SAVED_VIEW_TABLES.tasks}
                  currentState={viewState}
                  isModified={
                    !savedViewStatesEqual(viewState, TASKS_DEFAULT_VIEW_STATE)
                  }
                  onApply={applySavedView}
                  onReset={resetTableView}
                />
                <DataTableDensityToggle />
                <DataTableColumnsMenu />
              </>
            }
          >
            <SegmentedControl
              value={status}
              options={statusOptions}
              ariaLabel={t("statusLabel")}
              onChange={(next) => {
                void setStatus(next);
                tableState.resetPaging();
              }}
            />
          </DataTableSearchFilterBar>
        }
        paginationSlot={
          <KeysetPagination
            hasPreviousPage={tableState.hasPreviousPage}
            hasNextPage={Boolean(activeQuery.data?.nextCursor)}
            onPreviousPage={tableState.handlePreviousPage}
            onNextPage={() =>
              tableState.handleNextPage(activeQuery.data?.nextCursor ?? null)
            }
            pageSize={tableState.pageSize}
            onPageSizeChange={tableState.setPageSize}
            itemCount={tasks.length}
          />
        }
      />

      <TaskModal open={createModalOpen} onOpenChange={setCreateModalOpen} />
    </div>
  );
}
