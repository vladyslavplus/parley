import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import hintsEn from "../../../../messages/en/hints.json";
import insightsEn from "../../../../messages/en/insights.json";
import { queryKeys } from "@/constants/query-keys";
import type {
  ScoringKindStatus,
  ScoringRun,
  ScoringStatus,
} from "@/features/insights/types";

function kindStatus(
  kind: string,
  overrides: Partial<ScoringKindStatus> = {},
): ScoringKindStatus {
  return {
    kind,
    freshness: "fresh",
    effectiveModelVersion: "uplift-20261210",
    lastCompletedAt: "2026-12-15T10:00:00Z",
    lastCompletedModelVersion: "uplift-20261210",
    lastRunStatus: "completed",
    lastRunId: "run-1",
    activeRunId: null,
    contactsScored: 42,
    ordersChangedSinceLastRun: false,
    ...overrides,
  };
}

const mocks = vi.hoisted(() => ({
  status: null as ScoringStatus | null,
  run: null as ScoringRun | null,
  useScoringRun: vi.fn(),
  startMutate: vi.fn(),
}));

vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useScoringStatus: () => ({
    data: mocks.status,
    isPending: false,
    isError: false,
  }),
  useScoringRun: (runId: string | null) => mocks.useScoringRun(runId),
  useStartScoringRun: () => ({
    mutate: mocks.startMutate,
    isPending: false,
  }),
}));
vi.mock("@/features/campaigns/hooks/use-error-text", () => ({
  useErrorText: () => () => "error",
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: vi.fn(),
  showSuccessToast: vi.fn(),
}));

const { ScoringRunPanel } =
  await import("@/features/insights/components/scoring-run-panel");

function renderPanel(client: QueryClient) {
  return render(
    <QueryClientProvider client={client}>
      <NextIntlClientProvider
        locale="en"
        messages={{ insights: insightsEn, hints: hintsEn }}
      >
        <ScoringRunPanel
          mlStatus="ready"
          models={[{ kind: "uplift" } as never, { kind: "clv" } as never]}
        />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

function newClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

beforeEach(() => {
  mocks.status = {
    mlEnabled: true,
    scheduleEnabled: true,
    dailyRunLocalHour: 3,
    ordersChangedAt: null,
    uplift: kindStatus("uplift"),
    clv: kindStatus("clv", { freshness: "stale_age" }),
  };
  mocks.run = null;
  mocks.useScoringRun.mockReset();
  mocks.useScoringRun.mockImplementation((runId: string | null) =>
    runId === null
      ? { data: undefined, isError: false, error: null }
      : { data: mocks.run, isError: false, error: null },
  );
});

afterEach(cleanup);

describe("scoring run panel", () => {
  it("shows both freshness badges and follows an active background run", () => {
    mocks.status = {
      ...mocks.status!,
      uplift: kindStatus("uplift", {
        freshness: "running",
        activeRunId: "run-background",
      }),
    };
    mocks.run = {
      id: "run-background",
      kind: "uplift",
      status: "running",
      contactsScored: 5,
      contactsTotal: 10,
      contactsRejected: 0,
      contactsSkipped: 0,
      errorCode: null,
      startedAt: "2026-12-15T10:00:00Z",
      finishedAt: null,
    } as ScoringRun;

    renderPanel(newClient());

    expect(mocks.useScoringRun).toHaveBeenCalledWith("run-background");
    expect(
      screen.getByText(insightsEn.scoring.freshness.running),
    ).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.freshness.staleAge),
    ).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent(
      insightsEn.scoring.run.running,
    );
    expect(screen.getByRole("status")).toHaveTextContent("5");
  });

  it("invalidates the scoring status when a followed run completes", async () => {
    mocks.status = {
      ...mocks.status!,
      uplift: kindStatus("uplift", { activeRunId: "run-background" }),
    };
    mocks.run = {
      id: "run-background",
      kind: "uplift",
      status: "completed",
      contactsScored: 10,
      contactsTotal: 10,
      contactsRejected: 0,
      contactsSkipped: 0,
      errorCode: null,
      startedAt: "2026-12-15T10:00:00Z",
      finishedAt: "2026-12-15T10:01:00Z",
    } as ScoringRun;
    const client = newClient();
    const invalidateSpy = vi.spyOn(client, "invalidateQueries");

    renderPanel(client);

    await waitFor(() =>
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.insightsScoringStatus(),
      }),
    );
  });
});
