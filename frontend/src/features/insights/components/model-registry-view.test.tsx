import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it, vi } from "vitest";

import { ERROR_CODES } from "@/constants/error-codes";
import { ApiError } from "@/lib/errors";
import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";

function initialSettings() {
  return {
    mlEnabled: true,
    activeUpliftVersion: null as string | null,
    activeClvVersion: null as string | null,
    version: 5 as number | string,
    effectiveUpliftVersion: "uplift-available" as string | null,
    effectiveClvVersion: "clv-available" as string | null,
    contactCost: 0 as number | string,
    defaultConversionValue: null as number | string | null,
    currency: "USD",
  };
}

const state = vi.hoisted(() => ({
  canManage: false,
  save: vi.fn(),
  refetch: vi.fn(),
  errorToast: vi.fn(),
  successToast: vi.fn(),
  settings: {
    mlEnabled: true,
    activeUpliftVersion: null,
    activeClvVersion: null,
    version: 5,
    effectiveUpliftVersion: "uplift-available",
    effectiveClvVersion: "clv-available",
    contactCost: 0,
    defaultConversionValue: null,
    currency: "USD",
  } as ReturnType<typeof initialSettings>,
}));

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
    isActive: false,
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
vi.mock("@/features/insights/hooks/use-insights", () => ({
  useMlSettings: () => ({ data: state.settings, refetch: state.refetch }),
  useSaveMlSettings: () => ({
    mutateAsync: state.save,
    isPending: false,
  }),
}));
vi.mock("@/features/session/components/can", () => ({
  useCan: (permission: string) =>
    permission === "insights.ml.manage" ? state.canManage : false,
}));
vi.mock("@/features/campaigns/hooks/use-error-text", () => ({
  useErrorText: () => (error: unknown) => String(error),
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: (message: unknown) => state.errorToast(message),
  showSuccessToast: (message: unknown) => state.successToast(message),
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
  afterEach(() => {
    cleanup();
    state.canManage = false;
    state.save.mockReset();
  });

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
  afterEach(() => {
    cleanup();
    state.canManage = false;
    state.save.mockReset();
  });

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

describe("model registry active model action", () => {
  afterEach(() => {
    cleanup();
    state.canManage = false;
    state.save.mockReset();
    state.refetch.mockReset();
    state.errorToast.mockReset();
    state.successToast.mockReset();
    state.settings = initialSettings();
  });

  it("lets an admin activate an available uplift model and an available CLV model", async () => {
    state.canManage = true;
    state.save.mockResolvedValue({});
    renderRegistry();

    const upliftRow = within(rowOf("uplift-available"));
    const upliftButton = upliftRow.getByRole("button", {
      name: insightsEn.scoring.registry.makeActiveFor.replace(
        "{version}",
        "uplift-available",
      ),
    });
    expect(upliftButton).toHaveTextContent(
      insightsEn.scoring.registry.makeActive,
    );
    fireEvent.click(upliftButton);
    await waitFor(() =>
      expect(state.save).toHaveBeenCalledWith({
        mlEnabled: true,
        version: 5,
        activeUpliftVersion: "uplift-available",
      }),
    );

    state.save.mockClear();
    const clvRow = within(rowOf("clv-available"));
    fireEvent.click(
      clvRow.getByRole("button", {
        name: insightsEn.scoring.registry.makeActiveFor.replace(
          "{version}",
          "clv-available",
        ),
      }),
    );
    await waitFor(() =>
      expect(state.save).toHaveBeenCalledWith({
        mlEnabled: true,
        version: 5,
        activeClvVersion: "clv-available",
      }),
    );
  });

  it("reloads settings after a version conflict and retries with the new version", async () => {
    state.canManage = true;
    state.save.mockRejectedValueOnce(
      new ApiError({
        kind: "conflict",
        status: 409,
        code: ERROR_CODES.mlSettingsVersionConflict,
        detail: null,
        traceId: null,
        fieldErrors: {},
      }),
    );
    state.save.mockResolvedValueOnce({});
    state.refetch.mockImplementationOnce(async () => {
      state.settings = { ...state.settings, version: 2 };
      return { data: state.settings };
    });
    renderRegistry();

    const upliftButton = within(rowOf("uplift-available")).getByRole("button", {
      name: insightsEn.scoring.registry.makeActiveFor.replace(
        "{version}",
        "uplift-available",
      ),
    });
    fireEvent.click(upliftButton);

    await waitFor(() => expect(state.refetch).toHaveBeenCalledTimes(1));
    expect(state.errorToast).toHaveBeenCalledWith(
      insightsEn.scoring.registry.conflict,
    );
    await waitFor(() =>
      expect(
        within(rowOf("uplift-available")).getByRole("button", {
          name: insightsEn.scoring.registry.makeActiveFor.replace(
            "{version}",
            "uplift-available",
          ),
        }),
      ).toBeEnabled(),
    );

    fireEvent.click(
      within(rowOf("uplift-available")).getByRole("button", {
        name: insightsEn.scoring.registry.makeActiveFor.replace(
          "{version}",
          "uplift-available",
        ),
      }),
    );
    await waitFor(() =>
      expect(state.save).toHaveBeenLastCalledWith({
        mlEnabled: true,
        version: 2,
        activeUpliftVersion: "uplift-available",
      }),
    );
  });

  it("hides the action from non-managers and keeps it off unavailable models", () => {
    state.canManage = false;
    renderRegistry();
    expect(
      screen.queryByRole("button", {
        name: new RegExp(insightsEn.scoring.registry.makeActive),
      }),
    ).not.toBeInTheDocument();

    cleanup();
    state.canManage = true;
    renderRegistry();
    expect(
      within(rowOf("uplift-unavailable")).queryByRole("button", {
        name: new RegExp(insightsEn.scoring.registry.makeActive),
      }),
    ).not.toBeInTheDocument();
  });
});
