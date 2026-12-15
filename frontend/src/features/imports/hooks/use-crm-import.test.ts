import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, cleanup, renderHook, waitFor } from "@testing-library/react";
import { createElement, type ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { ERROR_CODES } from "@/constants/error-codes";
import { queryKeys } from "@/constants/query-keys";
import type {
  CrmImportJob,
  CrmImportPayload,
  CrmImportPreview,
} from "@/features/imports/types";
import { ApiError } from "@/lib/errors";

const mockBackendJson = vi.fn();
const mockShowErrorToast = vi.fn();
const mockShowSuccessToast = vi.fn();

vi.mock("next-intl", () => ({
  useLocale: () => "en",
  useTranslations: () => (key: string) => key,
}));

vi.mock("@/constants/limits", () => ({
  LIMITS: { importPollIntervalMs: 10 },
}));

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

vi.mock("@/lib/toasts", () => ({
  showErrorToast: (...args: unknown[]) => mockShowErrorToast(...args),
  showSuccessToast: (...args: unknown[]) => mockShowSuccessToast(...args),
}));

const { useCrmImport } = await import("./use-crm-import");

const payload: CrmImportPayload = {
  csvText: "first_name,email\nAda,ada@example.com",
  delimiter: ",",
  columnMapping: { first_name: "first_name", email: "email" },
  duplicateMode: "skip",
};

const preview: CrmImportPreview = {
  kind: "contacts",
  totalRows: 1,
  validRows: 1,
  createRows: 1,
  updateRows: 0,
  duplicateRows: 0,
  invalidRows: 0,
  hasMoreErrors: false,
  sampleRows: [],
  errors: [],
};

function makeJob(overrides: Partial<CrmImportJob> = {}): CrmImportJob {
  return {
    id: "imp-1",
    kind: "contacts",
    status: "queued",
    duplicateMode: "skip",
    totalRows: 10,
    processedRows: 0,
    createdRows: 0,
    updatedRows: 0,
    skippedRows: 0,
    failedRows: 0,
    hasErrorReport: false,
    errorCode: null,
    createdAt: new Date().toISOString(),
    completedAt: null,
    expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    ...overrides,
  };
}

function apiError(
  kind: "network" | "server" | "validation",
  status: number,
  detail: string | null,
): ApiError {
  return new ApiError({
    kind,
    status,
    code: null,
    detail,
    traceId: null,
    fieldErrors: {},
  });
}

describe("useCrmImport", () => {
  let queryClient: QueryClient;

  function wrapper({ children }: { children: ReactNode }) {
    return createElement(
      QueryClientProvider,
      { client: queryClient },
      children,
    );
  }

  beforeEach(() => {
    queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    mockBackendJson.mockReset();
    mockShowErrorToast.mockReset();
    mockShowSuccessToast.mockReset();
  });

  afterEach(() => {
    cleanup();
    vi.clearAllMocks();
  });

  it("calls the preview endpoint and exposes the preview result", async () => {
    mockBackendJson.mockResolvedValueOnce(preview);

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.previewImport(payload);
    });

    expect(mockBackendJson).toHaveBeenCalledWith(
      "/contacts/imports/preview",
      expect.objectContaining({
        method: "POST",
        body: {
          csvText: payload.csvText,
          delimiter: ",",
          columnMapping: payload.columnMapping,
          duplicateMode: "skip",
        },
        locale: "en",
      }),
    );
    await waitFor(() => {
      expect(result.current.preview).toEqual(preview);
    });
    expect(result.current.previewError).toBeNull();
  });

  it("exposes a localized preview error through describeError", async () => {
    mockBackendJson.mockRejectedValueOnce(
      apiError("validation", 400, "The file is empty."),
    );

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.previewImport(payload);
    });

    await waitFor(() => {
      expect(result.current.previewError).toBe("The file is empty.");
    });
    expect(result.current.preview).toBeUndefined();
    expect(mockShowErrorToast).toHaveBeenCalledWith("The file is empty.");
  });

  it("reuses the idempotency key for unsettled failures and starts a new key after a validation error", async () => {
    mockBackendJson
      .mockRejectedValueOnce(apiError("network", 0, null))
      .mockRejectedValueOnce(apiError("server", 500, "Server failed."))
      .mockRejectedValueOnce(apiError("validation", 400, "Invalid mapping."))
      .mockResolvedValueOnce(makeJob({ status: "queued" }));

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    for (let attempt = 0; attempt < 4; attempt += 1) {
      await act(async () => {
        await result.current.startImport(payload);
      });
    }

    expect(result.current.runState.phase).toBe("queued");
    const keys = mockBackendJson.mock.calls.map(
      (call) =>
        (call[1] as { headers: Record<string, string> }).headers[
          "Idempotency-Key"
        ],
    );
    expect(keys).toHaveLength(4);
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).toBe(keys[0]);
    expect(keys[3]).not.toBe(keys[0]);
    expect(mockBackendJson.mock.calls[0][0]).toBe("/contacts/imports");
    expect(mockBackendJson.mock.calls[0][1]).toEqual(
      expect.objectContaining({
        method: "POST",
        body: {
          csvText: payload.csvText,
          delimiter: ",",
          columnMapping: payload.columnMapping,
          duplicateMode: "skip",
        },
      }),
    );
    expect(mockShowErrorToast).toHaveBeenCalledWith("Invalid mapping.");

    act(() => {
      result.current.resetImport();
    });
  });

  it("polls queued -> running -> completed and invalidates the affected caches", async () => {
    mockBackendJson
      .mockResolvedValueOnce(makeJob({ id: "imp-42", status: "queued" }))
      .mockResolvedValueOnce(
        makeJob({
          id: "imp-42",
          status: "running",
          processedRows: 3,
          createdRows: 2,
          updatedRows: 1,
        }),
      )
      .mockResolvedValueOnce(
        makeJob({
          id: "imp-42",
          status: "completed",
          processedRows: 10,
          createdRows: 8,
          updatedRows: 1,
          skippedRows: 1,
          failedRows: 0,
        }),
      );
    const invalidateSpy = vi.spyOn(queryClient, "invalidateQueries");

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.startImport(payload);
    });
    expect(result.current.runState.phase).toBe("queued");

    await waitFor(() => {
      expect(result.current.runState.phase).toBe("completed");
    });

    expect(mockBackendJson).toHaveBeenCalledWith(
      "/contacts/imports/{id}",
      expect.objectContaining({ method: "GET", locale: "en" }),
      { id: "imp-42" },
    );
    expect(result.current.runState.job?.createdRows).toBe(8);
    await waitFor(() => {
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.contactsAll(),
      });
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.ordersAll(),
      });
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.activitiesAll(),
      });
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.dashboardOverview(),
      });
    });
    expect(mockShowSuccessToast).toHaveBeenCalledWith("completedToast");
  });

  it("reports a polling failure as pollFailed while keeping the job and localized detail", async () => {
    mockBackendJson
      .mockResolvedValueOnce(makeJob({ id: "imp-7", status: "queued" }))
      .mockRejectedValueOnce(
        apiError("network", 0, "Cannot reach the server."),
      );

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.startImport(payload);
    });

    await waitFor(() => {
      expect(result.current.runState.phase).toBe("pollFailed");
    });
    expect(result.current.runState.job?.id).toBe("imp-7");
    expect(result.current.runState.errorMessage).toBe(
      "Cannot reach the server.",
    );
    expect(mockShowErrorToast).toHaveBeenCalledWith("Cannot reach the server.");
  });

  it("resumes polling the same job after a transient poll error without starting a new import", async () => {
    mockBackendJson
      .mockResolvedValueOnce(makeJob({ id: "imp-5", status: "queued" }))
      .mockRejectedValueOnce(apiError("network", 0, null))
      .mockResolvedValueOnce(
        makeJob({
          id: "imp-5",
          status: "completed",
          processedRows: 10,
          createdRows: 9,
          skippedRows: 1,
        }),
      );
    const invalidateSpy = vi.spyOn(queryClient, "invalidateQueries");

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.startImport(payload);
    });

    await waitFor(() => {
      expect(result.current.runState.phase).toBe("pollFailed");
    });
    expect(result.current.runState.job?.id).toBe("imp-5");

    await act(async () => {
      await result.current.retry(payload);
    });

    await waitFor(() => {
      expect(result.current.runState.phase).toBe("completed");
    });

    const postCalls = mockBackendJson.mock.calls.filter(
      ([path, init]) =>
        path === "/contacts/imports" &&
        (init as { method?: string }).method === "POST",
    );
    expect(postCalls).toHaveLength(1);

    const getCalls = mockBackendJson.mock.calls.filter(
      ([path]) => path === "/contacts/imports/{id}",
    );
    expect(getCalls).toHaveLength(2);
    expect(getCalls[0][2]).toEqual({ id: "imp-5" });
    expect(getCalls[1][2]).toEqual({ id: "imp-5" });

    await waitFor(() => {
      expect(invalidateSpy).toHaveBeenCalledWith({
        queryKey: queryKeys.contactsAll(),
      });
    });
  });

  it("marks an expired import as expired", async () => {
    const expired = new Date(Date.now() - 1_000).toISOString();
    mockBackendJson
      .mockResolvedValueOnce(makeJob({ id: "imp-9", status: "running" }))
      .mockResolvedValueOnce(
        makeJob({
          id: "imp-9",
          status: "running",
          expiresAt: expired,
        }),
      );

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.startImport(payload);
    });

    await waitFor(() => {
      expect(result.current.runState.phase).toBe("expired");
    });
    expect(result.current.runState.errorMessage).toBe("errors.expired");
  });

  it("surfaces failed job error codes", async () => {
    mockBackendJson.mockResolvedValueOnce(
      makeJob({
        status: "failed",
        errorCode: ERROR_CODES.importProcessingFailed,
      }),
    );

    const { result } = renderHook(() => useCrmImport("contacts"), { wrapper });

    await act(async () => {
      await result.current.startImport(payload);
    });

    expect(result.current.runState.phase).toBe("failed");
    expect(result.current.runState.errorMessage).toBe(
      "errors.processingFailed",
    );
  });
});
