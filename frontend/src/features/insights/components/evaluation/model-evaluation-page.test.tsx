import { cleanup, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";

import hintsEn from "../../../../../messages/en/hints.json";
import insightsEn from "../../../../../messages/en/insights.json";
import { ERROR_CODES } from "@/constants/error-codes";
import { ApiError } from "@/lib/errors";
import { evaluationFixture } from "@/features/insights/components/evaluation/evaluation-fixture";

const state = vi.hoisted(() => ({
  evaluation: {} as Record<string, unknown>,
}));

vi.mock("@/features/insights/hooks/use-evaluation", () => ({
  useModelEvaluation: () => state.evaluation,
}));
vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useScoringModels: () => ({
    data: [{ version: "crm_uplift-test", isDefault: true }],
  }),
}));

const { ModelEvaluationPage } =
  await import("@/features/insights/components/model-evaluation-page");

beforeAll(() => {
  // jsdom has no ResizeObserver, which the chart container needs.
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
});

function renderPage() {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <ModelEvaluationPage version="crm_uplift-test" />
    </NextIntlClientProvider>,
  );
}

describe("model evaluation page", () => {
  afterEach(cleanup);

  it("names every known metric in plain words with value and interval, and skips unknown ones", () => {
    state.evaluation = {
      isPending: false,
      isError: false,
      data: evaluationFixture(),
    };
    renderPage();

    const metrics = insightsEn.scoring.evaluation.metrics;
    const table = screen.getByRole("table", {
      name: insightsEn.scoring.evaluation.metricsSection.caption,
    });
    const gain = within(table)
      .getByText(metrics.share_of_perfect_gain.label)
      .closest("tr");
    expect(gain).toHaveTextContent("91.0%");
    expect(gain).toHaveTextContent("88.0% – 94.0%");
    const pehe = within(table).getByText(metrics.pehe.label).closest("tr");
    expect(pehe).toHaveTextContent("3.1 p.p.");
    expect(within(table).queryByText("future_metric")).not.toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.evaluation.dataNote),
    ).toBeInTheDocument();
  });

  it("gives each chart a text alternative and a data table", () => {
    state.evaluation = {
      isPending: false,
      isError: false,
      data: evaluationFixture(),
    };
    renderPage();

    expect(screen.getAllByRole("img").length).toBe(3);
    expect(
      screen.getByRole("region", {
        name: insightsEn.scoring.evaluation.charts.qini.tableCaption,
      }),
    ).toBeInTheDocument();
  });

  it("explains a model without an evaluation instead of showing an error", () => {
    state.evaluation = {
      isPending: false,
      isError: true,
      data: undefined,
      error: new ApiError({
        kind: "not_found",
        status: 404,
        code: ERROR_CODES.scoringEvaluationNotFound,
        detail: null,
        traceId: null,
        fieldErrors: {},
      }),
    };
    renderPage();

    expect(
      screen.getByText(insightsEn.scoring.evaluation.empty.title),
    ).toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.evaluation.loadFailed),
    ).not.toBeInTheDocument();
  });
});
