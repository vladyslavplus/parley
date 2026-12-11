"use client";

import { useQuery } from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { backendJson } from "@/lib/api/bff-client";
import type { Company } from "@/features/crm/types";
import { BACKEND_PATHS } from "@/constants/routes";

export function useCompany(id: string, enabled = true) {
  const locale = useLocale();

  return useQuery({
    queryKey: queryKeys.company(id),
    enabled: Boolean(id) && enabled,
    queryFn: () =>
      backendJson<Company>(BACKEND_PATHS.companyById, { locale }, { id }),
  });
}
