import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";

import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";

const models = vi.hoisted(() => [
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
    isActive: true,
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
]);

vi.mock("@/features/insights/hooks/use-insights", () => ({
  useMlSettings: () => ({
    isPending: false,
    isError: false,
    data: {
      mlEnabled: true,
      activeUpliftVersion: "uplift-available",
      activeClvVersion: null,
      version: 1,
      effectiveUpliftVersion: "uplift-available",
      effectiveClvVersion: null,
    },
  }),
  useSaveMlSettings: () => ({ mutateAsync: vi.fn(), isPending: false }),
}));
vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useScoringModels: () => ({ data: models }),
  useScoringStatus: () => ({
    isPending: false,
    isError: false,
    data: {
      mlEnabled: true,
      scheduleEnabled: true,
      dailyRunLocalHour: 3,
      ordersChangedAt: null,
      uplift: {
        kind: "uplift",
        freshness: "fresh",
        effectiveModelVersion: "uplift-available",
        lastCompletedAt: "2026-12-15T10:00:00Z",
        lastCompletedModelVersion: "uplift-available",
        lastRunStatus: "completed",
        lastRunId: "run-1",
        activeRunId: null,
        contactsScored: 42,
        ordersChangedSinceLastRun: false,
      },
      clv: {
        kind: "clv",
        freshness: "never_scored",
        effectiveModelVersion: null,
        lastCompletedAt: null,
        lastCompletedModelVersion: null,
        lastRunStatus: "completed",
        lastRunId: null,
        activeRunId: null,
        contactsScored: null,
        ordersChangedSinceLastRun: false,
      },
    },
  }),
}));
vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children }: { href: string; children: ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));
vi.mock("@/features/campaigns/hooks/use-error-text", () => ({
  useErrorText: () => (error: unknown) => String(error),
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: vi.fn(),
  showSuccessToast: vi.fn(),
}));

const { MlSettingsPanel } =
  await import("@/features/insights/components/ml-settings-panel");

function renderPanel() {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ insights: insightsEn, hints: hintsEn }}
    >
      <MlSettingsPanel />
    </NextIntlClientProvider>,
  );
}

describe("ML settings model picker", () => {
  afterEach(cleanup);

  it("names the learner, marks the service default and says automatic follows it", async () => {
    renderPanel();

    const trigger = screen.getByRole("combobox", {
      name: insightsEn.ml.model.label,
    });
    trigger.focus();
    fireEvent.keyDown(trigger, { key: "Enter" });

    const automatic = await screen.findByRole("option", {
      name: insightsEn.ml.model.followServiceDefault,
    });
    expect(automatic).toBeInTheDocument();

    const serviceDefault = screen.getByRole("option", {
      name: new RegExp(
        `uplift-available · T-learner · ${insightsEn.scoring.serviceDefault} · ${insightsEn.ml.model.inUse}`,
      ),
    });
    expect(serviceDefault).toBeInTheDocument();

    const other = screen.getByRole("option", {
      name: /uplift-unavailable · S-learner/,
    });
    expect(other.textContent).not.toContain(insightsEn.scoring.serviceDefault);
  });

  it("shows the automatic scoring schedule and both freshness states", () => {
    renderPanel();

    expect(
      screen.getByText(insightsEn.scoring.status.title),
    ).toBeInTheDocument();
    expect(screen.getByText(/03:00/)).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.freshness.fresh),
    ).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.freshness.neverScored),
    ).toBeInTheDocument();
  });

  it("lists an unavailable model but does not let it be chosen", async () => {
    renderPanel();

    const trigger = screen.getByRole("combobox", {
      name: insightsEn.ml.model.label,
    });
    trigger.focus();
    fireEvent.keyDown(trigger, { key: "Enter" });

    const unavailable = await screen.findByRole("option", {
      name: new RegExp(
        `uplift-unavailable.*${insightsEn.ml.model.unavailable}`,
      ),
    });
    expect(unavailable).toHaveAttribute("aria-disabled", "true");

    const available = screen.getByRole("option", {
      name: /uplift-available/,
    });
    expect(available).not.toHaveAttribute("aria-disabled", "true");
  });
});
