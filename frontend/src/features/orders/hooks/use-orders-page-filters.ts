"use client";

import { parseAsString, parseAsStringLiteral, useQueryState } from "nuqs";
import {
  ORDER_CANCELLATION_FILTERS,
  ORDER_SOURCES,
} from "@/features/orders/types";

// URL state of the orders page beyond the shared table state (search, sort,
// paging). Unknown values in the URL read as "not set".
export function useOrdersPageFilters() {
  const [orderedFrom, setOrderedFrom] = useQueryState(
    "orderedFrom",
    parseAsString.withDefault(""),
  );
  const [orderedTo, setOrderedTo] = useQueryState(
    "orderedTo",
    parseAsString.withDefault(""),
  );
  const [source, setSource] = useQueryState(
    "source",
    parseAsStringLiteral(ORDER_SOURCES),
  );
  const [cancellations, setCancellations] = useQueryState(
    "cancellations",
    parseAsStringLiteral(ORDER_CANCELLATION_FILTERS),
  );

  return {
    orderedFrom,
    orderedTo,
    source,
    cancellations,
    setOrderedFrom,
    setOrderedTo,
    setSource,
    setCancellations,
  };
}
