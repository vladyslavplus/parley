import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import insightsEn from "../../../../messages/en/insights.json";

const state = vi.hoisted(() => ({ scores: [] as Record<string, unknown>[] }));

vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useContactScores: () => ({
    isPending: false,
    data: { contactId: "c-1", scores: state.scores },
  }),
}));

const { UpliftCell } =
  await import("@/features/insights/components/uplift-cell");

function upliftScore(value: number, pTreated: number, pControl: number) {
  return {
    kind: "uplift",
    value,
    pTreated,
    pControl,
    pAlive: null,
    expectedPurchases: null,
    expectedAverageValue: null,
    horizonDays: null,
    currency: null,
  };
}

function renderCell() {
  return render(
    <NextIntlClientProvider locale="en" messages={{ insights: insightsEn }}>
      <UpliftCell
        contactId="c-1"
        displayName="Ann"
        points="3.1"
        negative={false}
      />
    </NextIntlClientProvider>,
  );
}

describe("UpliftCell", () => {
  beforeEach(() => {
    state.scores = [];
  });

  afterEach(() => {
    cleanup();
  });

  it("shows the served uplift as the change, not the difference of the arm chances", () => {
    // The served uplift (3.1 points) differs from pTreated - pControl (2.3 points) on purpose.
    state.scores = [upliftScore(0.031, 0.42, 0.397)];
    renderCell();

    fireEvent.click(
      screen.getByRole("button", { name: "Show the chances for Ann" }),
    );

    expect(screen.getByText("+3.1 pp from contacting.")).toBeInTheDocument();
    expect(
      screen.queryByText("+2.3 pp from contacting."),
    ).not.toBeInTheDocument();
    expect(screen.getByText("With contact")).toBeInTheDocument();
  });
});
