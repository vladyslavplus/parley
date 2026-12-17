import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { ERROR_CODES } from "@/constants/error-codes";
import { queryKeys } from "@/constants/query-keys";
import type {
  ClvRefitReadinessView,
  ClvRefitRunView,
} from "@/features/insights/types";
import { ApiError } from "@/lib/errors";
import insightsEn from "../../../../messages/en/insights.json";

function initialSettings() {
  return {
    mlEnabled: true,
    activeUpliftVersion: null as string | null,
    activeClvVersion: null as string | null,
    version: 5 as number | string,
    effectiveUpliftVersion: "uplift-available" as string | null,
    effectiveClvVersion: "clv-public" as string | null,
    contactCost: 0 as number | string,
    defaultConversionValue: null as number | string | null,
    currency: "USD",
  };
}

const state = vi.hoisted(() => ({
  canManage: false,
  readiness: null as ClvRefitReadinessView | null,
  readinessPending: false,
  readinessError: false,
  run: null as ClvRefitRunView | null,
  useRun: vi.fn(),
  startMutate: vi.fn(),
  startPending: false,
  startError: null as unknown,
  settings: initialSettings() as ReturnType<typeof initialSettings> | null,
  save: vi.fn(),
  refetch: vi.fn(),
  errorToast: vi.fn(),
  successToast: vi.fn(),
}));

vi.mock("@/features/insights/hooks/use-clv-refit", () => ({
  useClvRefitReadiness: () => ({
    data: state.readiness,
    isPending: state.readinessPending,
    isError: state.readinessError,
    error: new Error("readiness failed"),
  }),
  useClvRefitRun: (runId: string | null) => state.useRun(runId),
  useStartClvRefit: () => ({
    mutate: state.startMutate,
    isPending: state.startPending,
    isError: state.startError !== null,
    error: state.startError,
  }),
}));
vi.mock("@/features/insights/hooks/use-insights", () => ({
  useMlSettings: () => ({
    data: state.settings,
    refetch: state.refetch,
  }),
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
  useErrorText: () => () => "error",
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: (message: unknown) => state.errorToast(message),
  showSuccessToast: (message: unknown) => state.successToast(message),
}));

const { ClvRefitPanel } =
  await import("@/features/insights/components/clv-refit-panel");

function newClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

function panelTree() {
  return (
    <NextIntlClientProvider locale="en" messages={{ insights: insightsEn }}>
      <ClvRefitPanel />
    </NextIntlClientProvider>
  );
}

function renderPanel(client = newClient()) {
  return render(
    <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
  );
}

function readyReadiness(
  overrides: Partial<ClvRefitReadinessView> = {},
): ClvRefitReadinessView {
  return {
    mlEnabled: true,
    ready: true,
    customersCount: 12,
    minimumCustomers: 10,
    maximumCustomers: 5000,
    repeatCustomersCount: 4,
    minimumRepeatCustomers: 3,
    activeRunId: null,
    latestRun: null,
    ...overrides,
  };
}

function runView(overrides: Partial<ClvRefitRunView> = {}): ClvRefitRunView {
  return {
    id: "run-new",
    status: "queued",
    modelVersion: null,
    customersUsed: 0,
    repeatCustomersUsed: 0,
    errorCode: null,
    createdAt: "2026-12-16T10:00:00Z",
    startedAt: null,
    completedAt: null,
    ...overrides,
  };
}

beforeEach(() => {
  state.canManage = false;
  state.readiness = {
    mlEnabled: true,
    ready: false,
    customersCount: 5,
    minimumCustomers: 10,
    maximumCustomers: 5000,
    repeatCustomersCount: 2,
    minimumRepeatCustomers: 3,
    activeRunId: null,
    latestRun: null,
  };
  state.readinessPending = false;
  state.readinessError = false;
  state.run = null;
  state.startPending = false;
  state.startError = null;
  state.settings = initialSettings();
  state.useRun.mockReset();
  state.useRun.mockImplementation((runId: string | null) =>
    runId === null
      ? { data: undefined, isError: false, error: null }
      : { data: state.run, isError: false, error: null },
  );
  state.startMutate.mockReset();
  state.save.mockReset();
  state.refetch.mockReset();
  state.errorToast.mockReset();
  state.successToast.mockReset();
});

afterEach(cleanup);

describe("CLV refit panel", () => {
  it("shows readiness counts and a disabled button below the thresholds", () => {
    state.canManage = true;
    renderPanel();

    expect(
      screen.getByText(insightsEn.scoring.clvRefit.title),
    ).toBeInTheDocument();
    expect(screen.getByText("5 / 10")).toBeInTheDocument();
    expect(screen.getByText("2 / 3")).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.clvRefit.insufficient),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: insightsEn.scoring.clvRefit.start,
      }),
    ).toBeDisabled();
  });

  it("starts a refit, follows it to completion, and makes the model active", async () => {
    state.canManage = true;
    state.readiness = readyReadiness();
    state.run = runView({ status: "running" });
    state.startMutate.mockImplementation(
      (
        _variables: unknown,
        options?: { onSuccess?: (run: ClvRefitRunView) => void },
      ) => {
        options?.onSuccess?.(runView());
      },
    );
    state.save.mockResolvedValue({
      ...initialSettings(),
      activeClvVersion: "clv-org-20261216",
      effectiveClvVersion: "clv-org-20261216",
    });
    const client = newClient();
    const invalidateSpy = vi.spyOn(client, "invalidateQueries");
    const view = render(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    const button = screen.getByRole("button", {
      name: insightsEn.scoring.clvRefit.start,
    });
    expect(button).toBeEnabled();
    fireEvent.click(button);

    expect(state.startMutate).toHaveBeenCalledTimes(1);
    expect(state.useRun).toHaveBeenCalledWith("run-new");
    expect(screen.getByRole("status")).toHaveTextContent(
      insightsEn.scoring.clvRefit.running,
    );

    state.run = runView({
      status: "completed",
      modelVersion: "clv-org-20261216",
      customersUsed: 12,
      repeatCustomersUsed: 4,
      completedAt: "2026-12-16T10:05:00Z",
    });
    view.rerender(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    expect(
      await screen.findByText(
        insightsEn.scoring.clvRefit.completed.replace(
          "{version}",
          "clv-org-20261216",
        ),
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Used 12 customers and 4 repeat buyers."),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.insightsClvRefitReadiness(),
      });
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.insightsModels(),
      });
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.insightsScoringStatus(),
      });
    });

    const makeActive = screen.getByRole("button", {
      name: insightsEn.scoring.registry.makeActiveFor.replace(
        "{version}",
        "clv-org-20261216",
      ),
    });
    fireEvent.click(makeActive);
    await waitFor(() =>
      expect(state.save).toHaveBeenCalledWith({
        mlEnabled: true,
        version: 5,
        activeClvVersion: "clv-org-20261216",
      }),
    );
  });

  it("hides the refit trigger from a viewer without manage permission", () => {
    state.canManage = false;
    state.readiness = readyReadiness();
    renderPanel();

    expect(screen.getByText("12 / 10")).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.clvRefit.ready),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: insightsEn.scoring.clvRefit.start,
      }),
    ).not.toBeInTheDocument();
  });

  it("shows a localized failure alert when the refit run fails", () => {
    state.canManage = true;
    state.readiness = readyReadiness({ activeRunId: "run-failed" });
    state.run = runView({
      id: "run-failed",
      status: "failed",
      errorCode: ERROR_CODES.clvRefitConvergenceFailed,
    });
    renderPanel();

    expect(screen.getByRole("alert")).toHaveTextContent(
      insightsEn.scoring.errors.clvRefitConvergenceFailed,
    );
  });

  it("keeps the completed outcome after readiness refetches with latestRun", () => {
    state.canManage = true;
    state.readiness = readyReadiness({ activeRunId: "run-new" });
    state.run = runView({ id: "run-new", status: "running" });
    const client = newClient();
    const view = render(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );
    expect(screen.getByRole("status")).toHaveTextContent(
      insightsEn.scoring.clvRefit.running,
    );

    const completed = runView({
      id: "run-new",
      status: "completed",
      modelVersion: "clv-org-20261216",
      customersUsed: 12,
      repeatCustomersUsed: 4,
      completedAt: "2026-12-16T10:05:00Z",
    });
    state.readiness = readyReadiness({
      activeRunId: null,
      latestRun: completed,
    });
    state.run = completed;
    view.rerender(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    expect(
      screen.getByText(
        insightsEn.scoring.clvRefit.completed.replace(
          "{version}",
          "clv-org-20261216",
        ),
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: insightsEn.scoring.registry.makeActiveFor.replace(
          "{version}",
          "clv-org-20261216",
        ),
      }),
    ).toBeInTheDocument();
  });

  it("keeps the failure reason after readiness refetches with latestRun", () => {
    state.canManage = true;
    state.readiness = readyReadiness({ activeRunId: "run-failed" });
    state.run = runView({ id: "run-failed", status: "running" });
    const client = newClient();
    const view = render(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    const failed = runView({
      id: "run-failed",
      status: "failed",
      errorCode: ERROR_CODES.clvRefitConvergenceFailed,
    });
    state.readiness = readyReadiness({ activeRunId: null, latestRun: failed });
    state.run = failed;
    view.rerender(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    expect(screen.getByRole("alert")).toHaveTextContent(
      insightsEn.scoring.errors.clvRefitConvergenceFailed,
    );
  });

  it("does not show a stale success alert when latestRun is already active", () => {
    state.canManage = true;
    const latest = runView({
      id: "run-done",
      status: "completed",
      modelVersion: "clv-org-20261216",
      customersUsed: 12,
      repeatCustomersUsed: 4,
      completedAt: "2026-12-16T10:05:00Z",
    });
    state.readiness = readyReadiness({ latestRun: latest });
    state.run = latest;
    state.settings = {
      ...initialSettings(),
      activeClvVersion: "clv-org-20261216",
      effectiveClvVersion: "clv-org-20261216",
    };
    renderPanel();

    expect(
      screen.queryByText(
        insightsEn.scoring.clvRefit.completed.replace(
          "{version}",
          "clv-org-20261216",
        ),
      ),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: insightsEn.scoring.registry.makeActiveFor.replace(
          "{version}",
          "clv-org-20261216",
        ),
      }),
    ).not.toBeInTheDocument();
  });

  it("refreshes readiness when a refit is already running elsewhere", () => {
    state.canManage = true;
    state.readiness = readyReadiness();
    state.startMutate.mockImplementation(
      (
        _variables: unknown,
        options?: { onError?: (error: unknown) => void },
      ) => {
        options?.onError?.(
          new ApiError({
            kind: "conflict",
            status: 409,
            code: ERROR_CODES.clvRefitAlreadyRunning,
            detail: null,
            traceId: null,
            fieldErrors: {},
          }),
        );
      },
    );
    const client = newClient();
    const invalidateSpy = vi.spyOn(client, "invalidateQueries");
    render(
      <QueryClientProvider client={client}>{panelTree()}</QueryClientProvider>,
    );

    fireEvent.click(
      screen.getByRole("button", { name: insightsEn.scoring.clvRefit.start }),
    );

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: queryKeys.insightsClvRefitReadiness(),
    });
  });

  it("shows the in-progress badge instead of insufficient data while running", () => {
    state.readiness = {
      mlEnabled: true,
      ready: false,
      customersCount: 5,
      minimumCustomers: 10,
      maximumCustomers: 5000,
      repeatCustomersCount: 2,
      minimumRepeatCustomers: 3,
      activeRunId: "run-active",
      latestRun: null,
    };
    state.run = runView({ id: "run-active", status: "running" });
    renderPanel();

    expect(
      screen.getByText(insightsEn.scoring.clvRefit.inProgress),
    ).toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.clvRefit.insufficient),
    ).not.toBeInTheDocument();
  });

  it("shows the customer limit badge and the maximum when over the limit", () => {
    state.canManage = true;
    state.readiness = readyReadiness({
      ready: false,
      customersCount: 6000,
      maximumCustomers: 5000,
    });
    renderPanel();

    expect(
      screen.getByText(insightsEn.scoring.clvRefit.limitExceeded),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        insightsEn.scoring.clvRefit.customerLimit.replace("{maximum}", "5,000"),
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: insightsEn.scoring.clvRefit.start }),
    ).toBeDisabled();
  });

  it("shows the insufficient-data badge below the minimum", () => {
    state.readiness = readyReadiness({
      ready: false,
      customersCount: 9,
      minimumCustomers: 10,
    });
    renderPanel();

    expect(
      screen.getByText(insightsEn.scoring.clvRefit.insufficient),
    ).toBeInTheDocument();
    expect(
      screen.queryByText(insightsEn.scoring.clvRefit.ready),
    ).not.toBeInTheDocument();
  });

  it("maps a scoring service failure on a failed run to refit wording", () => {
    state.canManage = true;
    const failed = runView({
      id: "run-failed",
      status: "failed",
      errorCode: ERROR_CODES.scoringServiceUnavailable,
    });
    state.readiness = readyReadiness({ latestRun: failed });
    state.run = failed;
    renderPanel();

    const alert = screen.getByRole("alert");
    expect(alert).toHaveTextContent(
      insightsEn.scoring.errors.clvRefitServiceUnavailable,
    );
    expect(alert).not.toHaveTextContent(insightsEn.scoring.clvRefit.failed);
  });
});
