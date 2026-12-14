"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useLocale, useTranslations } from "next-intl";
import { useEffect, useRef, useState } from "react";

import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import { BACKEND_PATHS } from "@/constants/routes";
import { HEADERS } from "@/constants/session";
import { isUnsettledWrite } from "@/features/orders/lib/unsettled-write";
import type {
  CrmImportJob,
  CrmImportKind,
  CrmImportPayload,
  CrmImportPreview,
  CrmImportRequest,
  CrmImportRunState,
} from "@/features/imports/types";
import { backendJson } from "@/lib/api/bff-client";
import { describeError, toApiError } from "@/lib/errors";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

function importPaths(kind: CrmImportKind) {
  return kind === "contacts"
    ? {
        preview: BACKEND_PATHS.contactImportPreview,
        start: BACKEND_PATHS.contactImports,
        status: BACKEND_PATHS.contactImportById,
      }
    : {
        preview: BACKEND_PATHS.orderImportPreview,
        start: BACKEND_PATHS.orderImports,
        status: BACKEND_PATHS.orderImportById,
      };
}

function isJobExpired(expiresAt: string): boolean {
  return new Date(expiresAt).getTime() < Date.now();
}

function toRequest(
  payload: CrmImportPayload,
  kind: CrmImportKind,
): CrmImportRequest {
  return {
    csvText: payload.csvText,
    delimiter: payload.delimiter,
    columnMapping: payload.columnMapping,
    duplicateMode: kind === "contacts" ? payload.duplicateMode : "skip",
  };
}

export function useCrmImport(kind: CrmImportKind) {
  const locale = useLocale();
  const tErrors = useTranslations("errors.kinds");
  const t = useTranslations("crm.import");
  const queryClient = useQueryClient();
  const paths = importPaths(kind);
  const [attempt] = useState(() => new AttemptKey());
  const pollTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const generationRef = useRef(0);

  const [runState, setRunState] = useState<CrmImportRunState>({
    phase: "idle",
    job: null,
    errorMessage: null,
  });

  function cleanupTimer() {
    if (pollTimerRef.current) {
      clearTimeout(pollTimerRef.current);
      pollTimerRef.current = null;
    }
  }

  useEffect(() => {
    return () => {
      generationRef.current += 1;
      cleanupTimer();
    };
  }, []);

  function errorText(error: unknown): string {
    const apiError = toApiError(error);
    return describeError(apiError, (k) => tErrors(k));
  }

  function jobFailureMessage(errorCode: string | null): string {
    if (errorCode === ERROR_CODES.importExpired) return t("errors.expired");
    if (errorCode === ERROR_CODES.importEnqueueFailed) {
      return t("errors.enqueueFailed");
    }
    if (errorCode === ERROR_CODES.importFileFailed) {
      return t("errors.fileFailed");
    }
    if (errorCode === ERROR_CODES.importSourceMissing) {
      return t("errors.sourceMissing");
    }
    return t("errors.processingFailed");
  }

  function refreshAfterImport() {
    return Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.contactsAll() }),
      queryClient.invalidateQueries({ queryKey: queryKeys.ordersAll() }),
      queryClient.invalidateQueries({ queryKey: queryKeys.activitiesAll() }),
      queryClient.invalidateQueries({
        queryKey: queryKeys.dashboardOverview(),
      }),
    ]);
  }

  function handleCompleted(job: CrmImportJob, gen: number) {
    if (gen !== generationRef.current) return;
    cleanupTimer();
    setRunState({ phase: "completed", job, errorMessage: null });
    const changed = Number(job.createdRows) + Number(job.updatedRows);
    showSuccessToast(t("completedToast", { count: changed }));
    void refreshAfterImport();
  }

  async function applyJobState(job: CrmImportJob, gen: number) {
    if (gen !== generationRef.current) return;

    if (job.expiresAt && isJobExpired(job.expiresAt)) {
      cleanupTimer();
      setRunState({
        phase: "expired",
        job,
        errorMessage: t("errors.expired"),
      });
      return;
    }

    if (job.status === "completed") {
      handleCompleted(job, gen);
      return;
    }

    if (job.status === "failed") {
      cleanupTimer();
      const message = jobFailureMessage(job.errorCode);
      showErrorToast(message);
      setRunState({ phase: "failed", job, errorMessage: message });
      return;
    }

    setRunState({ phase: job.status, job, errorMessage: null });
    cleanupTimer();
    pollTimerRef.current = setTimeout(() => {
      void pollStatus(job.id, gen);
    }, LIMITS.importPollIntervalMs);
  }

  async function pollStatus(id: string, gen: number) {
    if (gen !== generationRef.current) return;
    try {
      const job = await backendJson<CrmImportJob>(
        paths.status,
        { method: "GET", locale },
        { id },
      );
      await applyJobState(job, gen);
    } catch (error) {
      if (gen !== generationRef.current) return;
      cleanupTimer();
      const message = errorText(error);
      showErrorToast(message);
      setRunState((previous) => ({
        ...previous,
        phase: "pollFailed",
        errorMessage: message,
      }));
    }
  }

  const previewMutation = useMutation({
    mutationFn: (payload: CrmImportPayload) =>
      backendJson<CrmImportPreview>(paths.preview, {
        method: "POST",
        body: toRequest(payload, kind),
        locale,
      }),
  });

  const startMutation = useMutation({
    mutationFn: async (payload: CrmImportPayload) => {
      const body = toRequest(payload, kind);
      const fingerprint = JSON.stringify(body);
      try {
        const job = await backendJson<CrmImportJob>(paths.start, {
          method: "POST",
          body,
          headers: { [HEADERS.idempotencyKey]: attempt.next(fingerprint) },
          locale,
        });
        attempt.finish();
        return job;
      } catch (error) {
        if (!isUnsettledWrite(error)) attempt.finish();
        throw error;
      }
    },
  });

  async function previewImport(payload: CrmImportPayload) {
    try {
      await previewMutation.mutateAsync(payload);
    } catch (error) {
      showErrorToast(errorText(error));
    }
  }

  async function startImport(payload: CrmImportPayload) {
    cleanupTimer();
    const gen = ++generationRef.current;
    setRunState({ phase: "starting", job: null, errorMessage: null });
    try {
      const job = await startMutation.mutateAsync(payload);
      await applyJobState(job, gen);
    } catch (error) {
      if (gen !== generationRef.current) return;
      const message = errorText(error);
      showErrorToast(message);
      setRunState({ phase: "failed", job: null, errorMessage: message });
    }
  }

  async function retry(payload: CrmImportPayload) {
    const currentJob = runState.job;
    if (
      runState.phase === "pollFailed" &&
      currentJob !== null &&
      (currentJob.status === "queued" || currentJob.status === "running")
    ) {
      cleanupTimer();
      const gen = ++generationRef.current;
      setRunState({
        phase: currentJob.status,
        job: currentJob,
        errorMessage: null,
      });
      await pollStatus(currentJob.id, gen);
      return;
    }
    if (
      currentJob === null ||
      currentJob.status === "failed" ||
      runState.phase === "expired"
    ) {
      await startImport(payload);
    }
  }

  function resetImport() {
    generationRef.current += 1;
    cleanupTimer();
    attempt.finish();
    previewMutation.reset();
    startMutation.reset();
    setRunState({ phase: "idle", job: null, errorMessage: null });
  }

  return {
    preview: previewMutation.data,
    previewPending: previewMutation.isPending,
    previewError: previewMutation.error
      ? errorText(previewMutation.error)
      : null,
    previewImport,
    startImport,
    retry,
    runState,
    resetImport,
  };
}
