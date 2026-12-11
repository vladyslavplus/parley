import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";

import hintsEn from "../../../../messages/en/hints.json";
import insightsEn from "../../../../messages/en/insights.json";
import { evaluationFixture } from "@/features/insights/components/evaluation/evaluation-fixture";

const saved = vi.hoisted(() => ({ mutateAsync: vi.fn() }));

function model(version: string, learner: string, isActive: boolean) {
  return {
    modelName: "crm_uplift",
    version,
    kind: "uplift",
    learner,
    isDefault: false,
    isAvailable: true,
    isActive,
  };
}

vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useScoringModels: () => ({
    isPending: false,
    isError: false,
    data: [
      model("uplift-s", "s_learner", true),
      model("uplift-t", "t_learner", false),
    ],
  }),
}));
vi.mock("@/features/insights/hooks/use-evaluation", () => ({
  useModelEvaluations: (versions: string[]) =>
    versions.map((version) => ({
      isPending: false,
      isError: false,
      data: evaluationFixture({ modelVersion: version }),
    })),
}));
vi.mock("@/features/insights/hooks/use-insights", () => ({
  useMlSettings: () => ({
    data: { mlEnabled: true, version: 3 },
    refetch: vi.fn(),
  }),
  useSaveMlSettings: () => ({
    mutateAsync: saved.mutateAsync,
    isPending: false,
    variables: undefined,
  }),
}));
vi.mock("@/features/session/components/can", () => ({ useCan: () => true }));
vi.mock("@/features/campaigns/hooks/use-error-text", () => ({
  useErrorText: () => () => "error",
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: vi.fn(),
  showSuccessToast: vi.fn(),
}));

const { ModelComparePage } =
  await import("@/features/insights/components/model-compare-page");

beforeAll(() => {
  // jsdom has no ResizeObserver, which the chart container needs.
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
});

function renderCompare(search: string) {
  return render(
    <NuqsTestingAdapter searchParams={search}>
      <NextIntlClientProvider
        locale="en"
        messages={{ insights: insightsEn, hints: hintsEn }}
      >
        <ModelComparePage />
      </NextIntlClientProvider>
    </NuqsTestingAdapter>,
  );
}

describe("model comparison", () => {
  afterEach(() => {
    cleanup();
    saved.mutateAsync.mockReset();
  });

  it("makes the chosen model active through the ML settings save", () => {
    saved.mutateAsync.mockResolvedValue({});
    renderCompare("?versions=uplift-s,uplift-t");

    const compare = insightsEn.scoring.compare;
    // The model in use has no action; the other one can be made active.
    expect(screen.getAllByText(compare.inUse)).toHaveLength(1);
    fireEvent.click(screen.getByRole("button", { name: compare.makeActive }));

    expect(saved.mutateAsync).toHaveBeenCalledWith({
      mlEnabled: true,
      version: 3,
      activeUpliftVersion: "uplift-t",
    });
  });

  it("shows both models' metrics side by side", () => {
    renderCompare("?versions=uplift-s,uplift-t");

    const table = screen.getByRole("table", {
      name: insightsEn.scoring.compare.metricsCaption,
    });
    const row = within(table)
      .getByText(insightsEn.scoring.evaluation.metrics.pehe.label)
      .closest("tr");
    expect(row).not.toBeNull();
    expect(within(row as HTMLElement).getAllByText("3.1 p.p.")).toHaveLength(2);
  });

  it("asks for at least two models when fewer are chosen", () => {
    renderCompare("?versions=uplift-s");

    expect(
      screen.getByText(insightsEn.scoring.compare.tooShort),
    ).toBeInTheDocument();
  });
});
