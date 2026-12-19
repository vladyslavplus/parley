"use client";

import {
  keepPreviousData,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { ERROR_CODES } from "@/constants/error-codes";
import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import type {
  SavedTableView,
  SavedTableViewState,
} from "@/features/crm/saved-views/saved-view-state";
import { backendJson, backendVoid } from "@/lib/api/bff-client";
import type { Schemas } from "@/lib/api/schemas";
import { toApiError } from "@/lib/errors";

function isStaleViewError(error: unknown): boolean {
  const code = toApiError(error).code;
  return (
    code === ERROR_CODES.savedViewVersionConflict ||
    code === ERROR_CODES.savedViewNotFound
  );
}

export function useSavedViews(tableKey: string, enabled = true) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.savedViewsList(tableKey),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async () => {
      const views = await backendJson<SavedTableView[]>(
        BACKEND_PATHS.savedViews,
        {
          locale,
          query: { table: tableKey },
        },
      );
      return Array.isArray(views) ? views : [];
    },
  });
}

export interface CreateSavedViewInput {
  tableKey: string;
  name: string;
  isShared: boolean;
  state: SavedTableViewState;
}

export interface UpdateSavedViewInput {
  name: string;
  isShared: boolean;
  state: SavedTableViewState;
  version: number | string;
}

export function useSavedViewMutations(tableKey: string) {
  const locale = useLocale();
  const queryClient = useQueryClient();

  async function invalidateViews() {
    await Promise.all([
      queryClient.invalidateQueries({
        queryKey: queryKeys.savedViewsList(tableKey),
      }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.savedViewsAll(),
      }),
    ]);
  }

  async function create(input: CreateSavedViewInput): Promise<SavedTableView> {
    const body: Schemas["CreateSavedViewRequest"] = {
      tableKey: input.tableKey,
      name: input.name,
      isShared: input.isShared,
      state: input.state,
    };
    const created = await backendJson<SavedTableView>(
      BACKEND_PATHS.savedViews,
      { method: "POST", body, locale },
    );
    await invalidateViews();
    return created;
  }

  async function update(
    id: string,
    input: UpdateSavedViewInput,
  ): Promise<SavedTableView> {
    const body: Schemas["UpdateSavedViewRequest"] = {
      name: input.name,
      isShared: input.isShared,
      state: input.state,
      version: input.version,
    };
    try {
      const updated = await backendJson<SavedTableView>(
        BACKEND_PATHS.savedViewById,
        { method: "PUT", body, locale },
        { id },
      );
      await invalidateViews();
      return updated;
    } catch (caught) {
      if (isStaleViewError(caught)) await invalidateViews();
      throw caught;
    }
  }

  async function remove(id: string): Promise<void> {
    try {
      await backendVoid(
        BACKEND_PATHS.savedViewById,
        { method: "DELETE", locale },
        { id },
      );
      await invalidateViews();
    } catch (caught) {
      if (isStaleViewError(caught)) await invalidateViews();
      throw caught;
    }
  }

  return { create, update, remove };
}
