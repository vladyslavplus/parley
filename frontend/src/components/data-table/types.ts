import type {
  ColumnDef,
  OnChangeFn,
  PaginationState,
  SortingState,
  Table,
  VisibilityState,
} from "@tanstack/react-table";
import type { ReactNode } from "react";

export type TableDensity = "compact" | "comfortable";

export interface DataTableProps<TData> {
  columns: ColumnDef<TData, unknown>[];
  data: TData[];
  getRowId: (row: TData) => string;
  loading?: boolean;
  isFetching?: boolean;
  emptyTitle?: string;
  emptyDescription?: string;
  emptyAction?: ReactNode;
  onRowClick?: (row: TData) => void;
  /** Extra classes for one body row, for a row-level cue such as an accent. */
  getRowClassName?: (row: TData) => string | undefined;
  bulkActions?: (
    selectedRows: TData[],
    clearSelection: () => void,
  ) => ReactNode;
  initialPageSize?: number;
  className?: string;

  // Controlled TanStack states
  sorting?: SortingState;
  onSortingChange?: OnChangeFn<SortingState>;
  pagination?: PaginationState;
  onPaginationChange?: OnChangeFn<PaginationState>;
  globalFilter?: string;
  onGlobalFilterChange?: OnChangeFn<string>;
  columnVisibility?: VisibilityState;
  onColumnVisibilityChange?: OnChangeFn<VisibilityState>;
  density?: TableDensity;
  onDensityChange?: (density: TableDensity) => void;

  // Server mode
  manualPagination?: boolean;
  manualSorting?: boolean;
  pageCount?: number;
  paginationSlot?: ReactNode;

  // Custom toolbar composition
  toolbar?: ReactNode;
  // Page owns search/filters; skip the built-in "Filter records" toolbar.
  hideToolbar?: boolean;
}

export interface DataTableContextValue<TData> {
  table: Table<TData>;
  density: TableDensity;
  setDensity: (d: TableDensity) => void;
  searchValue: string;
  onSearchChange: (value: string) => void;
}
