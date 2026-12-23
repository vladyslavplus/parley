"use client";

import type { OnChangeFn, SortingState } from "@tanstack/react-table";
import { parseAsString, parseAsStringLiteral, useQueryState } from "nuqs";
import { useEffect, useState } from "react";

import { useKeysetPaging } from "@/components/data-table";
import { LIMITS } from "@/constants/limits";

const DEFAULT_SORT = "name";

// Search, sort and keyset paging shared by every CRM list. All of it lives in
// the URL; the search input is debounced before it is written.
export function useCrmListState() {
  const [q, setQ] = useQueryState("q", parseAsString.withDefault(""));
  const [searchInput, setSearchInput] = useState(q);
  const [prevQ, setPrevQ] = useState(q);
  if (prevQ !== q) {
    setPrevQ(q);
    setSearchInput(q);
  }

  const [sort, setSort] = useQueryState(
    "sort",
    parseAsString.withDefault(DEFAULT_SORT),
  );
  const [order, setOrder] = useQueryState(
    "order",
    parseAsStringLiteral(["asc", "desc"] as const).withDefault("asc"),
  );

  const paging = useKeysetPaging();
  const { setAfter, resetPaging } = paging;

  useEffect(() => {
    const timer = setTimeout(() => {
      const trimmed = searchInput.trim();
      const nextQ =
        trimmed.length >= LIMITS.searchMinQueryLength ? trimmed : "";
      if (nextQ !== q) {
        void setQ(nextQ);
        void setAfter("");
      }
    }, LIMITS.searchDebounceMs);

    return () => clearTimeout(timer);
  }, [searchInput, q, setQ, setAfter]);

  const sorting: SortingState = sort
    ? [{ id: sort, desc: order === "desc" }]
    : [{ id: DEFAULT_SORT, desc: false }];

  const onSortingChange: OnChangeFn<SortingState> = (updater) => {
    const next = typeof updater === "function" ? updater(sorting) : updater;
    if (next.length > 0) {
      void setSort(next[0].id === "created" ? "created" : DEFAULT_SORT);
      void setOrder(next[0].desc ? "desc" : "asc");
    } else {
      void setSort(DEFAULT_SORT);
      void setOrder("asc");
    }
    resetPaging();
  };

  function clearSearch() {
    setSearchInput("");
    void setQ("");
    resetPaging();
  }

  return {
    q,
    setQ,
    searchInput,
    setSearchInput,
    clearSearch,
    sort,
    setSort,
    order,
    setOrder,
    sorting,
    onSortingChange,
    paging,
  };
}

export type CrmListState = ReturnType<typeof useCrmListState>;
