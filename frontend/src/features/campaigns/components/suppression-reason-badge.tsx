"use client";

import { useTranslations } from "next-intl";

import {
  SUPPRESSION_REASONS,
  type SuppressionReason,
} from "@/features/campaigns/types";
import { cn } from "@/lib/utils";

const TONES: Record<string, string> = {
  [SUPPRESSION_REASONS.unsubscribed]: "bg-muted text-muted-foreground",
  [SUPPRESSION_REASONS.manual]: "bg-info/10 text-info",
  [SUPPRESSION_REASONS.hardBounce]: "bg-destructive/10 text-destructive",
  [SUPPRESSION_REASONS.complaint]: "bg-warning/10 text-warning",
};

export function SuppressionReasonBadge({ reason }: { reason: string }) {
  const t = useTranslations("campaigns.suppressions.reasons");
  const known = reason in TONES;
  return (
    <span
      className={cn(
        "inline-flex h-5 items-center rounded-full px-2 text-[11px] font-medium",
        TONES[reason] ?? "bg-muted text-muted-foreground",
      )}
    >
      {known ? t(reason as SuppressionReason) : reason}
    </span>
  );
}
