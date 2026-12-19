"use client";

import {
  keepPreviousData,
  queryOptions,
  useQuery,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import type {
  Segment,
  SegmentDefinition,
  SegmentFilters,
  SegmentPage,
  SegmentPreview,
  Template,
  TemplateFilters,
  TemplatePage,
  TemplatePreview,
} from "@/features/campaigns/types";
import { backendJson } from "@/lib/api/bff-client";
import { BACKEND_PATHS } from "@/constants/routes";

export function useTemplates(
  filters: TemplateFilters = {},
  options?: { enabled?: boolean },
) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.templatesList({ ...filters }),
    queryFn: () =>
      backendJson<TemplatePage>(BACKEND_PATHS.templates, {
        locale,
        query: {
          q: filters.q?.trim() || undefined,
          after: filters.after ?? undefined,
          limit: filters.limit ?? LIMITS.libraryPageSize,
        },
      }),
    staleTime: LIMITS.queryStaleTimeMs,
    placeholderData: keepPreviousData,
    enabled: options?.enabled ?? true,
  });
}

export function useSegments(
  filters: SegmentFilters = {},
  options?: { enabled?: boolean },
) {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.segmentsList({ ...filters }),
    queryFn: () =>
      backendJson<SegmentPage>(BACKEND_PATHS.segments, {
        locale,
        query: {
          q: filters.q?.trim() || undefined,
          after: filters.after ?? undefined,
          limit: filters.limit ?? LIMITS.libraryPageSize,
        },
      }),
    staleTime: LIMITS.queryStaleTimeMs,
    placeholderData: keepPreviousData,
    enabled: options?.enabled ?? true,
  });
}

// Full template (source included): needed by the editor, not by the list.
export function useTemplate(id: string | null | undefined) {
  const locale = useLocale();
  return useQuery({
    queryKey: [...queryKeys.templatesAll(), "detail", id] as const,
    queryFn: () =>
      backendJson<Template>(
        BACKEND_PATHS.templateById,
        { locale },
        { id: id ?? "" },
      ),
    enabled: Boolean(id),
  });
}

export function useSegment(id: string | null | undefined) {
  const locale = useLocale();
  return useQuery({
    queryKey: [...queryKeys.segmentsAll(), "detail", id] as const,
    queryFn: () =>
      backendJson<Segment>(
        BACKEND_PATHS.segmentById,
        { locale },
        { id: id ?? "" },
      ),
    enabled: Boolean(id),
  });
}

// Server-rendered sample of the SAVED template. The key carries the version so
// a save refreshes the preview and nothing else does.
export function templatePreviewQueryOptions(
  id: string,
  version: number | string,
  locale: string,
) {
  return queryOptions({
    queryKey: queryKeys.templatePreview(id, version),
    queryFn: () =>
      backendJson<TemplatePreview>(
        BACKEND_PATHS.templatePreview,
        { method: "POST", locale },
        { id },
      ),
    retry: false,
  });
}

export function useTemplatePreview(
  id: string | null | undefined,
  version: number | string | undefined,
) {
  const locale = useLocale();
  return useQuery({
    ...templatePreviewQueryOptions(id ?? "", version ?? 0, locale),
    enabled: Boolean(id) && version !== undefined,
  });
}

export function useSegmentPreview(
  definition: SegmentDefinition,
  enabled: boolean,
  segmentId?: string | null,
) {
  const locale = useLocale();
  const savedSegmentId = segmentId ?? null;
  return useQuery({
    queryKey: queryKeys.segmentPreview(definition, savedSegmentId),
    queryFn: () =>
      backendJson<SegmentPreview>(BACKEND_PATHS.segmentsPreview, {
        method: "POST",
        locale,
        body: definition,
        query: { segmentId: savedSegmentId ?? undefined },
      }),
    enabled,
    retry: false,
    placeholderData: keepPreviousData,
  });
}
