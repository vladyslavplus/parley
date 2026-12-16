import { cleanup, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it, vi } from "vitest";

import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";

const rows = vi.hoisted(() => [
  {
    modelName: "crm_uplift",
    version: "uplift-available",
    kind: "uplift",
    learner: "t_learner",
    isDefault: true,
    featureSchemaVersion: 1,
    provenance: "semi_synthetic",
    trainedAt: "2026-11-10T00:00:00Z",
    syncedAt: "2026-11-11T00:00:00Z",
    metrics: {},
    isAvailable: true,
    isActive: false,
  },
  {
    modelName: "crm_uplift",
    version: "uplift-unavailable",
    kind: "uplift",
    learner: "s_learner",
    isDefault: false,
    featureSchemaVersion: 1,
    provenance: "semi_synthetic",
    trainedAt: "2026-11-09T00:00:00Z",
    syncedAt: "2026-11-10T00:00:00Z",
    metrics: {},
    isAvailable: false,
    isActive: false,
  },
  {
    modelName: "clv_bgnbd_gg",
    version: "clv-available",
    kind: "clv",
    learner: null,
    isDefault: true,
    featureSchemaVersion: 1,
    provenance: "public_dataset",
    trainedAt: "2026-11-10T00:00:00Z",
    syncedAt: "2026-11-11T00:00:00Z",
    metrics: {},
    isAvailable: true,
    isActive: true,
  },
]);

vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useScoringModels: () => ({ isPending: false, isError: false, data: rows }),
  useMlStatus: () => ({ data: { mlStatus: "ready" } }),
  useSyncScoringModels: () => ({ mutate: vi.fn(), isPending: false }),
  useScoringStatus: () => ({
    isPending: false,
    isError: false,
    data: null,
  }),
  useScoringRun: () => ({ data: undefined, isError: false }),
  useStartScoringRun: () => ({ mutate: vi.fn(), isPending: false }),
}));
vi.mock("@/features/session/components/can", () => ({
  useCan: () => false,
}));

const { ModelRegistryView } =
  await import("@/features/insights/components/model-registry-view");

function renderRegistry() {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <ModelRegistryView />
    </NextIntlClientProvider>,
  );
}

function rowOf(version: string) {
  const row = screen.getByText(version).closest("tr");
  if (!row) throw new Error(`No row for ${version}`);
  return row;
}

describe("model registry learners and default", () => {
  afterEach(cleanup);

  it("names the learner of an uplift model and marks the service default", () => {
    renderRegistry();

    const defaultRow = within(rowOf("uplift-available"));
    expect(
      defaultRow.getByText(insightsEn.scoring.learners.tLearner.label),
    ).toBeInTheDocument();
    expect(
      defaultRow.getByText(insightsEn.scoring.serviceDefault),
    ).toBeInTheDocument();

    const otherRow = within(rowOf("uplift-unavailable"));
    expect(
      otherRow.getByText(insightsEn.scoring.learners.sLearner.label),
    ).toBeInTheDocument();
    expect(
      otherRow.queryByText(insightsEn.scoring.serviceDefault),
    ).not.toBeInTheDocument();
  });

  it("leaves the learner empty for a CLV model", () => {
    renderRegistry();

    const clvRow = within(rowOf("clv-available"));
    expect(
      clvRow.queryByText(insightsEn.scoring.learners.sLearner.label),
    ).not.toBeInTheDocument();
    expect(
      clvRow.queryByText(insightsEn.scoring.learners.tLearner.label),
    ).not.toBeInTheDocument();
  });
});

describe("model registry availability", () => {
  afterEach(cleanup);

  it("labels a model the last sync no longer saw as unavailable", () => {
    renderRegistry();

    const unavailable = within(rowOf("uplift-unavailable"));
    expect(
      unavailable.getByText(insightsEn.scoring.registry.unavailable),
    ).toBeInTheDocument();
    expect(
      unavailable.queryByText(insightsEn.scoring.registry.activeNo),
    ).not.toBeInTheDocument();

    const available = within(rowOf("uplift-available"));
    expect(
      available.getByText(insightsEn.scoring.registry.activeNo),
    ).toBeInTheDocument();
  });
});
