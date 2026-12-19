import type { TableDensity } from "@/components/data-table/types";
import { LIMITS } from "@/constants/limits";
import type { Schemas } from "@/lib/api/schemas";

// The table keys the backend accepts for saved views.
export const SAVED_VIEW_TABLES = {
  contacts: "contacts",
  companies: "companies",
  deals: "deals",
  tasks: "tasks",
  orders: "orders",
} as const;

export type SavedViewTableKey =
  (typeof SAVED_VIEW_TABLES)[keyof typeof SAVED_VIEW_TABLES];

export type SavedTableView = Schemas["SavedTableViewDto"];
export type SavedTableViewState = Schemas["SavedTableViewState"];

const ALLOWED_PAGE_SIZES: readonly number[] = LIMITS.tablePageSizes;

function validPageSize(value: unknown): number | null {
  const numeric =
    typeof value === "number" ? value : Number.parseInt(String(value), 10);
  return ALLOWED_PAGE_SIZES.includes(numeric) ? numeric : null;
}

// Canonical form used when comparing two states and when deciding whether a
// table still shows its default view: empty filters and hidden columns dropped,
// keys and columns sorted, numbers normalized.
export function normalizeSavedViewState(
  state: SavedTableViewState,
): SavedTableViewState {
  const filters: Record<string, string> = {};
  for (const [key, raw] of Object.entries(state.filters ?? {}).sort(
    ([a], [b]) => a.localeCompare(b),
  )) {
    const value = typeof raw === "string" ? raw.trim() : "";
    if (value) filters[key] = value;
  }
  const hiddenColumns = [
    ...new Set(
      (state.hiddenColumns ?? []).filter(
        (column): column is string => typeof column === "string",
      ),
    ),
  ].sort();
  const sort = typeof state.sort === "string" ? state.sort.trim() : "";
  const order = typeof state.order === "string" ? state.order.trim() : "";
  const density = typeof state.density === "string" ? state.density.trim() : "";
  return {
    filters,
    sort: sort || null,
    order: order || null,
    pageSize: validPageSize(state.pageSize),
    density: density || null,
    hiddenColumns,
  };
}

export function savedViewStatesEqual(
  left: SavedTableViewState,
  right: SavedTableViewState,
): boolean {
  return (
    JSON.stringify(normalizeSavedViewState(left)) ===
    JSON.stringify(normalizeSavedViewState(right))
  );
}

export function savedViewFilter(
  state: SavedTableViewState,
  key: string,
): string {
  const value = state.filters?.[key];
  return typeof value === "string" ? value : "";
}

export function savedViewSort(
  state: SavedTableViewState,
  allowed: readonly string[],
  fallback: string,
): string {
  const value = typeof state.sort === "string" ? state.sort.trim() : "";
  return value && allowed.includes(value) ? value : fallback;
}

export function savedViewOrder(
  state: SavedTableViewState,
  fallback: "asc" | "desc",
): "asc" | "desc" {
  return state.order === "asc" || state.order === "desc"
    ? state.order
    : fallback;
}

export function savedViewPageSize(
  state: SavedTableViewState,
  fallback: number = LIMITS.defaultTablePageSize,
): number {
  return validPageSize(state.pageSize) ?? fallback;
}

export function savedViewDensity(
  state: SavedTableViewState,
  fallback: TableDensity = "compact",
): TableDensity {
  return state.density === "compact" || state.density === "comfortable"
    ? state.density
    : fallback;
}
