import { cleanup, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it } from "vitest";

import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";
import { ScoringFreshnessBadge } from "@/features/insights/components/scoring-freshness-badge";
import type { ScoringFreshness } from "@/features/insights/types";

function renderBadge(freshness: string, lastCompletedAt: string | null = null) {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <ScoringFreshnessBadge
        status={{
          freshness: freshness as ScoringFreshness,
          lastCompletedAt,
        }}
      />
    </NextIntlClientProvider>,
  );
}

describe("scoring freshness badge", () => {
  afterEach(cleanup);

  const cases = [
    { freshness: "fresh", label: insightsEn.scoring.freshness.fresh },
    {
      freshness: "stale_orders_changed",
      label: insightsEn.scoring.freshness.staleOrdersChanged,
    },
    { freshness: "running", label: insightsEn.scoring.freshness.running },
    {
      freshness: "never_scored",
      label: insightsEn.scoring.freshness.neverScored,
    },
  ] as const;

  it.each(cases)(
    "shows the localized label for $freshness and never the raw code",
    ({ freshness, label }) => {
      renderBadge(freshness);
      expect(screen.getByText(label)).toBeInTheDocument();
      expect(screen.queryByText(freshness)).not.toBeInTheDocument();
    },
  );

  it("never prints an unknown server code raw", () => {
    renderBadge("future_state");
    expect(
      screen.getByText(insightsEn.scoring.freshness.unknown),
    ).toBeInTheDocument();
    expect(screen.queryByText("future_state")).not.toBeInTheDocument();
  });
});
