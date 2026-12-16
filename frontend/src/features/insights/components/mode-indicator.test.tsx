import { cleanup, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it } from "vitest";

import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";
import insightsUk from "../../../../messages/uk/insights.json";
import { ModeIndicator } from "@/features/insights/components/mode-indicator";

function renderIndicator(modelProvenance: string | null) {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <ModeIndicator
        mode="ml"
        mlStatus="ready"
        modelProvenance={modelProvenance}
        canRun
      />
    </NextIntlClientProvider>,
  );
}

describe("mode indicator", () => {
  afterEach(cleanup);

  it("badges the active model and marks a stub loudly", () => {
    renderIndicator("stub");

    expect(
      screen.getByText(insightsEn.scoring.provenance.stub).parentElement,
    ).toHaveClass("text-warning");
  });

  it("shows no badge when the list has no model to name", () => {
    renderIndicator(null);

    expect(
      screen.queryByText(insightsEn.scoring.provenance.stub),
    ).not.toBeInTheDocument();
  });

  it("shows the uplift freshness badge in ML mode when the scores are stale", () => {
    render(
      <NextIntlClientProvider
        locale="en"
        messages={{ insights: insightsEn, hints: hintsEn }}
      >
        <ModeIndicator
          mode="ml"
          mlStatus="ready"
          modelProvenance="semi_synthetic"
          canRun
          upliftFreshness="stale_orders_changed"
          upliftLastCompletedAt="2026-12-15T10:00:00Z"
        />
      </NextIntlClientProvider>,
    );

    expect(
      screen.getByText(insightsEn.scoring.freshness.staleOrdersChanged),
    ).toBeInTheDocument();
  });

  it("describes the model neutrally in both locales", () => {
    expect(insightsEn.mode.ml.body).not.toMatch(/demo/i);
    expect(insightsUk.mode.ml.body).not.toMatch(/демо/i);
  });
});
