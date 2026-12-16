import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { describe, expect, it, vi } from "vitest";

import { queryKeys } from "@/constants/query-keys";
import { useSaveMlSettings } from "./use-insights";

vi.mock("next-intl", () => ({
  useLocale: () => "en",
}));

const mockBackendJson = vi.fn();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

describe("useSaveMlSettings", () => {
  it("invalidates the scoring status when ML settings are saved", async () => {
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    const statusKey = queryKeys.insightsScoringStatus();
    queryClient.setQueryData(statusKey, {
      mlEnabled: true,
      scheduleEnabled: true,
      dailyRunLocalHour: 3,
      ordersChangedAt: null,
      uplift: {
        kind: "uplift",
        freshness: "fresh",
        effectiveModelVersion: "uplift-available",
        lastCompletedAt: null,
        lastCompletedModelVersion: null,
        lastRunStatus: null,
        lastRunId: null,
        activeRunId: null,
        contactsScored: null,
        ordersChangedSinceLastRun: false,
      },
      clv: {
        kind: "clv",
        freshness: "never_scored",
        effectiveModelVersion: null,
        lastCompletedAt: null,
        lastCompletedModelVersion: null,
        lastRunStatus: null,
        lastRunId: null,
        activeRunId: null,
        contactsScored: null,
        ordersChangedSinceLastRun: false,
      },
    });
    expect(queryClient.getQueryState(statusKey)?.isInvalidated).toBe(false);

    const saved = {
      mlEnabled: false,
      activeUpliftVersion: null,
      activeClvVersion: null,
      version: 2,
      effectiveUpliftVersion: null,
      effectiveClvVersion: null,
    };
    mockBackendJson.mockResolvedValueOnce(saved);
    const invalidateSpy = vi.spyOn(queryClient, "invalidateQueries");

    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(() => useSaveMlSettings(), { wrapper });

    await result.current.mutateAsync({ mlEnabled: false, version: 1 });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: queryKeys.insightsScoringStatus(),
    });
    expect(queryClient.getQueryState(statusKey)?.isInvalidated).toBe(true);
  });
});
