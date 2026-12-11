"use client";

import { useQueries, useQuery } from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import type { ModelEvaluation } from "@/features/insights/types";
import { backendJson } from "@/lib/api/bff-client";

function evaluationQuery(version: string, locale: string) {
  return {
    queryKey: queryKeys.insightsModelEvaluation(version),
    queryFn: () =>
      backendJson<ModelEvaluation>(
        BACKEND_PATHS.insightsModelEvaluation,
        { locale },
        { version },
      ),
  };
}

// The evaluation report of one model version. A model without a report (CLV,
// stub) answers 404 `insights.scoring.evaluation_not_found`; the page shows that
// as an empty state.
export function useModelEvaluation(version: string) {
  const locale = useLocale();
  return useQuery(evaluationQuery(version, locale));
}

// The reports of several versions at once, in the order of `versions`.
export function useModelEvaluations(versions: readonly string[]) {
  const locale = useLocale();
  return useQueries({
    queries: versions.map((version) => evaluationQuery(version, locale)),
  });
}
