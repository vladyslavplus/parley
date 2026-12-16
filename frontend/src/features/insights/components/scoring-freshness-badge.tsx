"use client";

import { useLocale, useTranslations } from "next-intl";

import { Badge } from "@/components/ui/badge";
import { freshnessMeta } from "@/features/insights/lib/scoring";
import type { ScoringKindStatus } from "@/features/insights/types";
import { formatRelativeAge } from "@/lib/formatters";

// Localized freshness of one scoring kind. The server's code never reaches the
// screen; an optional relative age follows the badge when a last run exists.
export function ScoringFreshnessBadge({
  status,
  showAge = false,
}: {
  status: Pick<ScoringKindStatus, "freshness" | "lastCompletedAt">;
  showAge?: boolean;
}) {
  const t = useTranslations("insights.scoring");
  const locale = useLocale();
  const meta = freshnessMeta(status.freshness);
  return (
    <span className="inline-flex flex-wrap items-center gap-1.5">
      <Badge tone={meta.tone} shape="pill">
        {t(meta.key)}
      </Badge>
      {showAge && status.lastCompletedAt ? (
        <span className="text-[11px] text-muted-foreground tabular-nums">
          {formatRelativeAge(status.lastCompletedAt, locale)}
        </span>
      ) : null}
    </span>
  );
}
