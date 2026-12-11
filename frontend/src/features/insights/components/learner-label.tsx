"use client";

import { useTranslations } from "next-intl";

import { InfoHint } from "@/components/ui/info-hint";
import { learnerKeyOf } from "@/features/insights/lib/scoring";

// The uplift learner of a model: its technical name, with a hint that says what
// it means in plain words. Renders nothing for a model without a learner (CLV).
export function LearnerLabel({ learner }: { learner: string | null }) {
  const t = useTranslations("insights.scoring.learners");
  const key = learnerKeyOf(learner);
  if (!key) return null;
  return (
    <span className="inline-flex items-center gap-1 whitespace-nowrap font-mono text-[11px] text-foreground">
      {t(`${key}.label`)}
      <InfoHint>{t(`${key}.hint`)}</InfoHint>
    </span>
  );
}
