import { cleanup, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import hintsEn from "../../../../messages/en/hints.json";
import insightsEn from "../../../../messages/en/insights.json";

const state = vi.hoisted(() => ({
  canViewNumbers: false,
  clvProvenance: "public_dataset",
  isColdStart: false,
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: () => state.canViewNumbers,
}));
vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useContactScores: () => ({
    isPending: false,
    data: {
      contactId: "c-1",
      rfmSegment: "champions",
      upliftSegment: "persuadable",
      clvSegment: "high_value_active",
      scores: [
        {
          kind: "uplift",
          modelName: "crm_uplift",
          modelVersion: "crm_uplift-20261110-b2fb7b5",
          provenance: "semi_synthetic",
          scoredAt: "2026-11-11T08:00:00Z",
          value: 0.023,
          pTreated: 0.42,
          pControl: 0.397,
          pAlive: null,
          expectedPurchases: null,
          expectedAverageValue: null,
          horizonDays: null,
          currency: null,
          clvLow: null,
          clvHigh: null,
          isColdStart: null,
        },
        {
          kind: "clv",
          modelName: "clv_bgnbd_gg",
          modelVersion: "clv_bgnbd_gg-20261109-14e62fd",
          provenance: state.clvProvenance,
          scoredAt: "2026-11-11T08:00:00Z",
          value: 1241,
          pTreated: null,
          pControl: null,
          pAlive: 0.91,
          expectedPurchases: 3.7,
          expectedAverageValue: 335,
          horizonDays: 365,
          currency: "GBP",
          clvLow: 890,
          clvHigh: 1620,
          isColdStart: state.isColdStart,
        },
      ],
    },
  }),
  useScoringModels: () => ({
    data: [
      {
        kind: "uplift",
        isActive: true,
        segmentRules: {
          do_not_disturb_uplift_below: -1,
          persuadable_uplift_at_least: 0.1,
          sure_thing_control_rate_at_least: 0.35,
        },
      },
    ],
  }),
}));

const { ContactScoresPanel } =
  await import("@/features/insights/components/contact-scores-panel");

function renderPanel() {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <ContactScoresPanel contactId="c-1" />
    </NextIntlClientProvider>,
  );
}

beforeEach(() => {
  state.canViewNumbers = false;
  state.clvProvenance = "public_dataset";
  state.isColdStart = false;
});

afterEach(cleanup);

describe("contact scores panel", () => {
  it("shows the segment badge but no numbers without the ML view permission", () => {
    state.isColdStart = true;
    renderPanel();

    expect(screen.getByText("Likely to respond")).toBeInTheDocument();
    expect(screen.getByText("Champions")).toBeInTheDocument();
    expect(screen.getByText("High value, active")).toBeInTheDocument();
    expect(screen.queryByText(/pp/)).not.toBeInTheDocument();
    expect(screen.queryByText(/£/)).not.toBeInTheDocument();
    expect(screen.queryByText(/95% parameter range/)).not.toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.scores.expectedAverageValueLabel, {
        exact: false,
      }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.scores.coldStartNote),
    ).not.toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.scores.numbersHidden),
    ).toBeInTheDocument();
  });

  it("formats uplift, probabilities, CLV and P(alive) for a viewer", () => {
    state.canViewNumbers = true;
    renderPanel();

    // The CLV segment stays visible next to the other segment chips.
    expect(screen.getByText("High value, active")).toBeInTheDocument();

    // Uplift is percentage points with a sign and one decimal.
    expect(screen.getByText("+2.3 pp")).toBeInTheDocument();
    expect(
      screen.getByText(/probability to be \+2\.3 pp higher/),
    ).toBeInTheDocument();
    expect(
      screen.getByText("42 % with the message, 40 % without it."),
    ).toBeInTheDocument();

    // CLV carries its currency and the horizon in months.
    expect(screen.getByText("≈ £1,241 over 12 months")).toBeInTheDocument();

    // The 95% parameter uncertainty range is shown next to the CLV value.
    expect(
      screen.getByText("95% parameter range: £890 – £1,620"),
    ).toBeInTheDocument();

    // The CLV extra facts are labelled and formatted.
    expect(
      screen.getByText(/Probability the customer is still active: 91 %/),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Expected repeat purchases: ≈ 3\.7/),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Expected average order value: ≈ £335/),
    ).toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.scores.coldStartNote),
    ).not.toBeInTheDocument();

    // The demo model note sits next to the numbers, not in a footnote.
    expect(
      screen.getByText(insightsEn.scoring.scores.honestNote),
    ).toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.scores.numbersHidden),
    ).not.toBeInTheDocument();
  });

  it("states the model's own segment threshold in the badge tooltip", () => {
    state.canViewNumbers = true;
    renderPanel();

    const badge = screen.getByText("Likely to respond").closest("[title]");
    expect(badge).toHaveAttribute("title", "Why: uplift ≥ +10 pp");
  });

  it("shows the cold-start note and no demo warning for an organization model", () => {
    state.canViewNumbers = true;
    state.clvProvenance = "org_orders";
    state.isColdStart = true;
    renderPanel();

    const clvItem = screen
      .getByText(/clv_bgnbd_gg-20261109-14e62fd/)
      .closest("li");
    if (!clvItem) throw new Error("No CLV score item");
    const clv = within(clvItem);
    expect(
      clv.getByText(insightsEn.scoring.provenance.orgOrders),
    ).toBeInTheDocument();
    expect(
      clv.getByText(insightsEn.scoring.scores.coldStartNote),
    ).toBeInTheDocument();
    expect(
      clv.queryByText(insightsEn.scoring.scores.honestNote),
    ).not.toBeInTheDocument();
  });
});
