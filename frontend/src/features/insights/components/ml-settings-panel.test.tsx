import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { ERROR_CODES } from "@/constants/error-codes";
import { ApiError } from "@/lib/errors";
import insightsEn from "../../../../messages/en/insights.json";
import hintsEn from "../../../../messages/en/hints.json";

function initialSettings() {
  return {
    mlEnabled: true,
    activeUpliftVersion: "uplift-available" as string | null,
    activeClvVersion: null as string | null,
    version: 1 as number | string,
    effectiveUpliftVersion: "uplift-available" as string | null,
    effectiveClvVersion: "clv-available" as string | null,
    contactCost: "2.5" as number | string,
    defaultConversionValue: "15" as number | string | null,
    currency: "USD",
  };
}

const mocks = vi.hoisted(() => ({
  save: vi.fn(),
  refetch: vi.fn(),
  settings: {
    mlEnabled: true,
    activeUpliftVersion: "uplift-available",
    activeClvVersion: null,
    version: 1,
    effectiveUpliftVersion: "uplift-available",
    effectiveClvVersion: "clv-available",
    contactCost: "2.5",
    defaultConversionValue: "15",
    currency: "USD",
  } as ReturnType<typeof initialSettings>,
}));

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
    isOrganizationOwned: false,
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
    isOrganizationOwned: false,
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
    isOrganizationOwned: false,
  },
  {
    modelName: "clv_bgnbd_gg",
    version: "clv-org-20261216",
    kind: "clv",
    learner: null,
    isDefault: false,
    featureSchemaVersion: 1,
    provenance: "org_orders",
    trainedAt: "2026-12-16T00:00:00Z",
    syncedAt: "2026-12-16T00:00:00Z",
    metrics: {},
    isAvailable: true,
    isActive: false,
    isOrganizationOwned: true,
  },
]);

vi.mock("@/features/insights/hooks/use-insights", () => ({
  useMlSettings: () => ({
    isPending: false,
    isError: false,
    data: mocks.settings,
    refetch: mocks.refetch,
  }),
  useSaveMlSettings: () => ({
    mutateAsync: mocks.save,
    isPending: false,
  }),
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

function versionConflict() {
  return new ApiError({
    kind: "conflict",
    status: 409,
    code: ERROR_CODES.mlSettingsVersionConflict,
    detail: null,
    traceId: null,
    fieldErrors: {},
  });
}

function conflictItem(
  field: keyof typeof insightsEn.ml.conflict.fields,
  value: string,
) {
  return insightsEn.ml.conflict.item
    .replace("{setting}", insightsEn.ml.conflict.fields[field])
    .replace("{value}", value);
}

describe("ML settings model picker", () => {
  afterEach(() => {
    cleanup();
    mocks.save.mockReset();
    mocks.refetch.mockReset();
    mocks.settings = initialSettings();
  });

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

  it("offers the active CLV model selector and shows the effective model", async () => {
    renderPanel();

    expect(
      screen.getByText(
        insightsEn.ml.clvModel.effective.replace("{version}", "clv-available"),
      ),
    ).toBeInTheDocument();

    const trigger = screen.getByRole("combobox", {
      name: insightsEn.ml.clvModel.label,
    });
    trigger.focus();
    fireEvent.keyDown(trigger, { key: "Enter" });

    expect(
      await screen.findByRole("option", {
        name: new RegExp(
          `clv-available.*${insightsEn.scoring.serviceDefault}.*${insightsEn.ml.model.inUse}`,
        ),
      }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("option", {
        name: new RegExp(
          `clv-org-20261216.*${insightsEn.scoring.registry.organizationOwned}`,
        ),
      }),
    ).toBeInTheDocument();
  });

  it("sends changed economics and the CLV model on save", async () => {
    mocks.save.mockResolvedValue({});
    renderPanel();

    const costLabel = new RegExp(insightsEn.ml.economics.contactCost);
    expect(screen.getByLabelText(costLabel)).toHaveValue("2.5");
    expect(
      screen.getByLabelText(insightsEn.ml.economics.conversionValue),
    ).toHaveValue("15");
    const saveButton = screen.getByRole("button", {
      name: insightsEn.ml.save,
    });
    expect(saveButton).toBeDisabled();

    fireEvent.change(screen.getByLabelText(costLabel), {
      target: { value: "3.75" },
    });
    fireEvent.change(
      screen.getByLabelText(insightsEn.ml.economics.conversionValue),
      { target: { value: "" } },
    );
    const clvTrigger = screen.getByRole("combobox", {
      name: insightsEn.ml.clvModel.label,
    });
    clvTrigger.focus();
    fireEvent.keyDown(clvTrigger, { key: "Enter" });
    fireEvent.click(
      await screen.findByRole("option", { name: /clv-available/ }),
    );

    expect(saveButton).toBeEnabled();
    fireEvent.click(saveButton);

    await waitFor(() =>
      expect(mocks.save).toHaveBeenCalledWith({
        mlEnabled: true,
        version: 1,
        activeClvVersion: "clv-available",
        contactCost: 3.75,
        defaultConversionValue: null,
      }),
    );
  });

  it("blocks saving invalid economics with localized client errors", () => {
    renderPanel();

    const cost = screen.getByLabelText(
      new RegExp(insightsEn.ml.economics.contactCost),
    );
    const conversion = screen.getByLabelText(
      new RegExp(insightsEn.ml.economics.conversionValue),
    );
    const saveButton = screen.getByRole("button", {
      name: insightsEn.ml.save,
    });

    fireEvent.change(cost, { target: { value: "-1" } });
    expect(screen.getByText(/Enter a cost between 0/)).toBeInTheDocument();
    expect(saveButton).toBeDisabled();

    fireEvent.change(cost, { target: { value: "1.234" } });
    expect(screen.getByText(/at most two decimal places/)).toBeInTheDocument();
    expect(saveButton).toBeDisabled();

    fireEvent.change(cost, { target: { value: "1,234" } });
    expect(screen.getByText(/at most two decimal places/)).toBeInTheDocument();
    expect(saveButton).toBeDisabled();

    fireEvent.change(cost, { target: { value: "0" } });
    expect(screen.queryByText(/Enter a cost between 0/)).toBeNull();
    expect(saveButton).toBeEnabled();

    fireEvent.change(conversion, { target: { value: "0" } });
    expect(
      screen.getByText(/Enter a value greater than 0/),
    ).toBeInTheDocument();
    expect(saveButton).toBeDisabled();
  });

  it("accepts a decimal comma in both economics fields", async () => {
    mocks.save.mockResolvedValue({});
    renderPanel();

    const cost = screen.getByLabelText(
      new RegExp(insightsEn.ml.economics.contactCost),
    );
    const conversion = screen.getByLabelText(
      new RegExp(insightsEn.ml.economics.conversionValue),
    );
    fireEvent.change(cost, { target: { value: "5,50" } });
    fireEvent.change(conversion, { target: { value: "12,3" } });

    const saveButton = screen.getByRole("button", {
      name: insightsEn.ml.save,
    });
    expect(saveButton).toBeEnabled();
    fireEvent.click(saveButton);

    await waitFor(() =>
      expect(mocks.save).toHaveBeenCalledWith({
        mlEnabled: true,
        version: 1,
        contactCost: 5.5,
        defaultConversionValue: 12.3,
      }),
    );
  });

  it("warns about an edited cost that changed elsewhere and keeps the edit", async () => {
    renderPanel();
    const cost = screen.getByLabelText(
      new RegExp(insightsEn.ml.economics.contactCost),
    );
    fireEvent.change(cost, { target: { value: "5" } });
    mocks.save.mockRejectedValueOnce(versionConflict());
    mocks.save.mockResolvedValueOnce({});
    mocks.refetch.mockImplementationOnce(async () => {
      mocks.settings = {
        ...mocks.settings,
        contactCost: "3",
        version: 2,
      };
      return { data: mocks.settings };
    });

    fireEvent.click(screen.getByRole("button", { name: insightsEn.ml.save }));

    const item = await screen.findByText(conflictItem("contactCost", "3"));
    expect(item.closest('[role="status"]')).not.toBeNull();
    expect(
      screen.queryByText(
        conflictItem(
          "activeUpliftVersion",
          insightsEn.ml.model.followServiceDefault,
        ),
      ),
    ).toBeNull();
    expect(mocks.refetch).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole("button", { name: insightsEn.ml.save }));
    await waitFor(() =>
      expect(mocks.save).toHaveBeenLastCalledWith({
        mlEnabled: true,
        version: 2,
        contactCost: 5,
      }),
    );
  });

  it("follows the reloaded switch when the admin only edited the cost", async () => {
    renderPanel();
    fireEvent.change(
      screen.getByLabelText(new RegExp(insightsEn.ml.economics.contactCost)),
      { target: { value: "5" } },
    );
    const mlSwitch = screen.getByRole("switch", {
      name: insightsEn.ml.switchLabel,
    });
    expect(mlSwitch).toHaveAttribute("aria-checked", "true");

    mocks.save.mockRejectedValueOnce(versionConflict());
    mocks.save.mockResolvedValueOnce({});
    mocks.refetch.mockImplementationOnce(async () => {
      mocks.settings = {
        ...mocks.settings,
        mlEnabled: false,
        version: 2,
      };
      return { data: mocks.settings };
    });

    fireEvent.click(screen.getByRole("button", { name: insightsEn.ml.save }));

    expect(
      await screen.findByText(
        conflictItem("mlEnabled", insightsEn.ml.state.off),
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("switch", { name: insightsEn.ml.switchLabel }),
    ).toHaveAttribute("aria-checked", "false");

    fireEvent.click(screen.getByRole("button", { name: insightsEn.ml.save }));
    await waitFor(() =>
      expect(mocks.save).toHaveBeenLastCalledWith({
        mlEnabled: false,
        version: 2,
        contactCost: 5,
      }),
    );
  });

  it("shows the generic conflict warning when compared values match", async () => {
    renderPanel();
    fireEvent.change(
      screen.getByLabelText(new RegExp(insightsEn.ml.economics.contactCost)),
      { target: { value: "5" } },
    );
    mocks.save.mockRejectedValueOnce(versionConflict());
    mocks.save.mockResolvedValueOnce({});
    mocks.refetch.mockImplementationOnce(async () => {
      mocks.settings = { ...mocks.settings, version: 2 };
      return { data: mocks.settings };
    });

    fireEvent.click(screen.getByRole("button", { name: insightsEn.ml.save }));

    expect(
      await screen.findByText(insightsEn.ml.conflict.generic),
    ).toBeInTheDocument();
  });
});
