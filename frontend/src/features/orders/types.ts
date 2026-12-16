import type { BACKEND_PATHS } from "@/constants/routes";
import type { paths } from "@/lib/api/schema";
import type { Schemas } from "@/lib/api/schemas";

export type Order = Schemas["OrderView"];
export type OrderPage = Schemas["KeysetCursorPageOfOrderView"];
export type OrdersSummary = Schemas["OrdersSummaryView"];
export type OrderWebhookConfig = Schemas["OrderWebhookConfigView"];
export type OrderWebhookSecret = Schemas["OrderWebhookSecretView"];

export const ORDER_SORTS = ["ordered", "amount"] as const;
export type OrderSort = (typeof ORDER_SORTS)[number];

// Closed sets of the API: `source` values and the cancellation filter.
export const ORDER_SOURCES = [
  "manual",
  "demo_seed",
  "demo_simulated",
  "csv_import",
  "webhook",
] as const;
export type OrderSource = (typeof ORDER_SOURCES)[number];

export const ORDER_CANCELLATION_FILTERS = [
  "include",
  "exclude",
  "only",
] as const;
export type OrderCancellationFilter =
  (typeof ORDER_CANCELLATION_FILTERS)[number];

// Query parameters of `GET /orders` as the generated API contract defines them.
export type OrdersQuery = NonNullable<
  paths[(typeof BACKEND_PATHS)["orders"]]["get"]["parameters"]["query"]
>;

// Filters the list and the summary share. A type alias (not an interface) so
// it satisfies the generic query-key shape.
export type OrderQueryFilters = Pick<
  OrdersQuery,
  | "q"
  | "contactId"
  | "companyId"
  | "orderedFrom"
  | "orderedTo"
  | "source"
  | "cancellations"
>;

export interface OrderFilters extends Omit<
  OrdersQuery,
  "sort" | "order" | "after" | "limit"
> {
  sort?: OrderSort;
  order?: "asc" | "desc";
  after?: string | null;
  limit?: number;
}
