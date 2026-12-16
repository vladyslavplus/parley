import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../messages/en/campaigns.json";
import errorsEn from "../../../../messages/en/errors.json";
import type { CampaignResultCharts as Charts } from "@/features/campaigns/types";

const mockBackendJson = vi.fn();
let charts: Charts = buildCharts();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

const { CampaignResultCharts } =
  await import("@/features/campaigns/results/campaign-result-charts");

function buildCharts(overrides: Partial<Charts> = {}): Charts {
  return {
    campaignId: "c-1",
    hasResults: true,
    windowClosed: true,
    scoreKind: "uplift",
    series: [
      {
        day: 1,
        date: "2026-11-02",
        treatmentConversions: 25,
        holdoutConversions: 1,
        treatmentRate: 0.25,
        holdoutRate: 0.125,
        lift: 0.125,
        liftCiLow: 0.05,
        liftCiHigh: 0.2,
      },
      {
        day: 2,
        date: "2026-11-03",
        treatmentConversions: 50,
        holdoutConversions: 2,
        treatmentRate: 0.5,
        holdoutRate: 0.25,
        lift: 0.25,
        liftCiLow: 0.15,
        liftCiHigh: 0.35,
      },
    ],
    deciles: [
      {
        decile: 1,
        scoreMin: 0.8,
        scoreMax: 0.95,
        scoreMean: 0.87,
        treatmentCount: 20,
        treatmentConversions: 5,
        treatmentRate: 0.25,
        holdoutCount: 10,
        holdoutConversions: 1,
        holdoutRate: 0.1,
        lift: 0.125,
        liftCiLow: 0.05,
        liftCiHigh: 0.2,
      },
      {
        decile: 2,
        scoreMin: 0.5,
        scoreMax: 0.79,
        scoreMean: 0.65,
        treatmentCount: 0,
        treatmentConversions: 0,
        treatmentRate: null,
        holdoutCount: 10,
        holdoutConversions: 1,
        holdoutRate: 0.1,
        lift: null,
        liftCiLow: null,
        liftCiHigh: null,
      },
    ],
    ...overrides,
  };
}

function renderCharts() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={client}>
      <NextIntlClientProvider
        locale="en"
        timeZone="UTC"
        messages={{ campaigns: campaignsEn, errors: errorsEn }}
      >
        <CampaignResultCharts campaignId="c-1" enabled />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

beforeAll(() => {
  // jsdom has no ResizeObserver, which the chart container needs.
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
});

afterEach(() => {
  cleanup();
  mockBackendJson.mockReset();
  charts = buildCharts();
});

describe("campaign result charts", () => {
  it("renders three accessible charts with their data tables and formatted values", async () => {
    mockBackendJson.mockResolvedValue(charts);
    renderCharts();

    expect(await screen.findAllByRole("img")).toHaveLength(3);

    const rates = screen.getByRole("region", {
      name: campaignsEn.results.charts.rates.tableCaption,
    });
    expect(within(rates).getByText("12.5%")).toBeInTheDocument();
    expect(within(rates).getByText("50%")).toBeInTheDocument();

    const lift = screen.getByRole("region", {
      name: campaignsEn.results.charts.lift.tableCaption,
    });
    expect(within(lift).getByText("+12.5 pp")).toBeInTheDocument();
    expect(within(lift).getByText("[+5 pp, +20 pp]")).toBeInTheDocument();

    const deciles = screen.getByRole("region", {
      name: campaignsEn.results.charts.deciles.tableCaption,
    });
    expect(within(deciles).getByText("+12.5 pp")).toBeInTheDocument();
    expect(
      within(deciles).getByText(campaignsEn.results.charts.deciles.scoreRange),
    ).toBeInTheDocument();
    expect(within(deciles).getByText("0.8 – 0.95")).toBeInTheDocument();
    expect(within(deciles).getAllByText("—")).toHaveLength(3);
  });

  it("renders the decile chart and data table cleanly without score ranges", async () => {
    charts = buildCharts({
      deciles: charts.deciles.map((decile) => ({
        ...decile,
        scoreMin: null,
        scoreMax: null,
        scoreMean: null,
      })),
    });
    mockBackendJson.mockResolvedValue(charts);
    renderCharts();

    expect(await screen.findAllByRole("img")).toHaveLength(3);

    const deciles = screen.getByRole("region", {
      name: campaignsEn.results.charts.deciles.tableCaption,
    });
    expect(
      within(deciles).queryByText(
        campaignsEn.results.charts.deciles.scoreRange,
      ),
    ).not.toBeInTheDocument();
    expect(deciles).not.toHaveTextContent("NaN");
    expect(within(deciles).queryByText("0 – 0")).not.toBeInTheDocument();
    expect(
      within(deciles).getByText(
        campaignsEn.results.charts.deciles.treatmentCount,
      ),
    ).toBeInTheDocument();
    expect(
      within(deciles).getByText(campaignsEn.results.charts.deciles.holdoutRate),
    ).toBeInTheDocument();
    expect(within(deciles).getByText("+12.5 pp")).toBeInTheDocument();
    for (const cell of within(deciles).getAllByRole("cell")) {
      expect(cell).not.toBeEmptyDOMElement();
    }
  });

  it("explains the decile threshold calmly when there are no score deciles", async () => {
    charts = buildCharts({ deciles: [] });
    mockBackendJson.mockResolvedValue(charts);
    renderCharts();

    expect(await screen.findAllByRole("img")).toHaveLength(2);
    expect(
      screen.getByText(campaignsEn.results.charts.emptyDecilesTitle),
    ).toBeInTheDocument();
    expect(screen.getByText(/at least 10/)).toBeInTheDocument();
  });

  it("labels expected-value deciles in the decile chart and table", async () => {
    charts = buildCharts({ scoreKind: "expected_value" });
    mockBackendJson.mockResolvedValue(charts);
    renderCharts();

    expect(
      await screen.findByText(
        campaignsEn.results.charts.decilesExpectedValue.title,
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("region", {
        name: campaignsEn.results.charts.decilesExpectedValue.tableCaption,
      }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        campaignsEn.results.charts.decilesExpectedValue.scoreRange,
      ),
    ).toBeInTheDocument();
  });
});
