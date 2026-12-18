"use client";

import { useWatch, type UseFormReturn } from "react-hook-form";

import { LIMITS } from "@/constants/limits";
import {
  SegmentGroupCard,
  type SegmentGroupErrors,
  type SegmentGroupLookups,
} from "@/features/campaigns/components/segment-group-card";
import {
  countSegmentNodes,
  type SegmentFormValues,
  type SegmentGroupFormValues,
} from "@/features/campaigns/lib/segment-definition";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import { useOwners } from "@/features/crm/hooks/use-owners";
import { useTags } from "@/features/crm/hooks/use-tags";
import {
  usePipeline,
  usePipelines,
} from "@/features/deals/hooks/use-pipelines";

interface Props {
  form: UseFormReturn<SegmentFormValues>;
}

export function SegmentFilterFields({ form }: Props) {
  const root = useWatch({ control: form.control, name: "root" });
  const rootValue: SegmentGroupFormValues = root ?? form.getValues("root");

  const tagsQuery = useTags({ limit: LIMITS.crmLookupLimit });
  const customFieldsQuery = useCustomFields("contact");
  const ownersQuery = useOwners({ limit: LIMITS.ownerPickerMaxLimit });
  const pipelinesQuery = usePipelines();
  const pipelineList = pipelinesQuery.data ?? [];
  const defaultPipeline =
    pipelineList.find((pipeline) => pipeline.isDefault) ?? pipelineList[0];
  const pipelineQuery = usePipeline(defaultPipeline?.id);
  const stages = [...(pipelineQuery.data?.stages ?? [])].sort(
    (first, second) => Number(first.position) - Number(second.position),
  );
  const stagesLoading =
    (pipelinesQuery.isPending && !pipelinesQuery.data) ||
    (Boolean(defaultPipeline?.id) &&
      pipelineQuery.isPending &&
      !pipelineQuery.data);

  const lookups: SegmentGroupLookups = {
    tags: tagsQuery.data?.items ?? [],
    owners: ownersQuery.data?.items ?? [],
    customFields: customFieldsQuery.data ?? [],
    stages,
    stagesLoading,
  };

  function updateRoot(next: SegmentGroupFormValues) {
    form.setValue("root", next, {
      shouldDirty: true,
      shouldValidate: form.formState.isSubmitted,
    });
  }

  return (
    <SegmentGroupCard
      group={rootValue}
      depth={0}
      totalNodes={countSegmentNodes(rootValue)}
      lookups={lookups}
      onChange={updateRoot}
      errors={
        form.formState.errors.root as unknown as SegmentGroupErrors | undefined
      }
    />
  );
}
