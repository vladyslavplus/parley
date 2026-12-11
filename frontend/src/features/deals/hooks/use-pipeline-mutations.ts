"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useLocale, useTranslations } from "next-intl";

import { ERROR_CODES } from "@/constants/error-codes";
import { queryKeys } from "@/constants/query-keys";
import type { Pipeline, PipelineStage } from "@/features/deals/types";
import { backendJson, backendVoid } from "@/lib/api/bff-client";
import type { Schemas } from "@/lib/api/schemas";
import { describeError, toApiError } from "@/lib/errors";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";
import { BACKEND_PATHS } from "@/constants/routes";

export interface StageInput {
  name: string;
  color: string;
  probabilityBps: number;
}

export function usePipelineMutations() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  const tCrm = useTranslations("crm");
  const tErrors = useTranslations("errors.kinds");
  const tSettings = useTranslations("settings.pipeline");

  function handleConflict(pipelineId: string) {
    showErrorToast(tCrm("conflict.title"), {
      description: tCrm("conflict.description"),
      action: {
        label: tCrm("conflict.reload"),
        onClick: () => {
          void queryClient.invalidateQueries({
            queryKey: queryKeys.pipeline(pipelineId),
          });
        },
      },
    });
    void queryClient.invalidateQueries({
      queryKey: queryKeys.pipeline(pipelineId),
    });
  }

  async function renamePipeline(
    id: string,
    name: string,
    version: number | string,
  ): Promise<Pipeline> {
    const body: Schemas["PipelineRenameRequest"] = {
      name,
      version,
    };

    try {
      const updated = await backendJson<Pipeline>(
        BACKEND_PATHS.pipelineById,
        {
          method: "PUT",
          body,
          locale,
        },
        { id },
      );

      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.pipeline(id) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.pipelinesAll() }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipelineBoard(id),
        }),
      ]);

      showSuccessToast(tSettings("saved"));
      return updated;
    } catch (err) {
      const apiErr = toApiError(err);
      if (
        apiErr.status === 409 ||
        apiErr.code === ERROR_CODES.concurrencyConflict
      ) {
        handleConflict(id);
      } else {
        showErrorToast(
          describeError(apiErr, (kind) =>
            tErrors(kind as Parameters<typeof tErrors>[0]),
          ),
        );
      }
      throw apiErr;
    }
  }

  async function createStage(
    pipelineId: string,
    input: StageInput,
  ): Promise<PipelineStage> {
    const body: Schemas["PipelineStageRequest"] = {
      name: input.name,
      color: input.color,
      probabilityBps: input.probabilityBps,
    };

    try {
      const created = await backendJson<PipelineStage>(
        BACKEND_PATHS.pipelineStages,
        {
          method: "POST",
          body,
          locale,
        },
        { id: pipelineId },
      );

      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipeline(pipelineId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipelineBoard(pipelineId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dealsAll() }),
      ]);

      showSuccessToast(tSettings("stageCreated"));
      return created;
    } catch (err) {
      const apiErr = toApiError(err);
      showErrorToast(
        describeError(apiErr, (kind) =>
          tErrors(kind as Parameters<typeof tErrors>[0]),
        ),
      );
      throw apiErr;
    }
  }

  async function updateStage(
    pipelineId: string,
    stageId: string,
    input: StageInput,
  ): Promise<PipelineStage> {
    const body: Schemas["PipelineStageRequest"] = {
      name: input.name,
      color: input.color,
      probabilityBps: input.probabilityBps,
    };

    try {
      const updated = await backendJson<PipelineStage>(
        BACKEND_PATHS.pipelineStageById,
        {
          method: "PUT",
          body,
          locale,
        },
        { id: pipelineId, stageId },
      );

      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipeline(pipelineId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipelineBoard(pipelineId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dealsAll() }),
      ]);

      showSuccessToast(tSettings("stageUpdated"));
      return updated;
    } catch (err) {
      const apiErr = toApiError(err);
      showErrorToast(
        describeError(apiErr, (kind) =>
          tErrors(kind as Parameters<typeof tErrors>[0]),
        ),
      );
      throw apiErr;
    }
  }

  async function deleteStage(
    pipelineId: string,
    stageId: string,
  ): Promise<void> {
    try {
      await backendVoid(
        BACKEND_PATHS.pipelineStageById,
        {
          method: "DELETE",
          locale,
        },
        { id: pipelineId, stageId },
      );

      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipeline(pipelineId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipelineBoard(pipelineId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dealsAll() }),
      ]);

      showSuccessToast(tSettings("stageDeleted"));
    } catch (err) {
      throw toApiError(err);
    }
  }

  async function reorderStages(
    pipelineId: string,
    stageIds: string[],
  ): Promise<Pipeline> {
    const body: Schemas["PipelineStageOrderRequest"] = {
      stageIds,
    };

    try {
      const updated = await backendJson<Pipeline>(
        BACKEND_PATHS.pipelineStagesOrder,
        {
          method: "PUT",
          body,
          locale,
        },
        { id: pipelineId },
      );

      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipeline(pipelineId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.pipelineBoard(pipelineId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dealsAll() }),
      ]);

      showSuccessToast(tSettings("stagesReordered"));
      return updated;
    } catch (err) {
      const apiErr = toApiError(err);
      showErrorToast(
        describeError(apiErr, (kind) =>
          tErrors(kind as Parameters<typeof tErrors>[0]),
        ),
      );
      throw apiErr;
    }
  }

  return {
    renamePipeline,
    createStage,
    updateStage,
    deleteStage,
    reorderStages,
  };
}
