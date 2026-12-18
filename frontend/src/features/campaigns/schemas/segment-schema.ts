import { z } from "zod";

import { LIMITS } from "@/constants/limits";
import type {
  SegmentCustomFieldFormValue,
  SegmentFormValues,
  SegmentGroupFormValues,
} from "@/features/campaigns/lib/segment-definition";
import {
  operatorRequiresValue,
  SEGMENT_CUSTOM_FIELD_OPERATOR_LIST,
  SEGMENT_MATCH_MODES,
} from "@/features/campaigns/types";
import { required, type ValidationT } from "@/lib/validation/fields";

export type { SegmentFormValues };

function hasGroupCriterion(group: SegmentGroupFormValues): boolean {
  return (
    group.ownerUserIds.length > 0 ||
    group.countryCodes.length > 0 ||
    group.tagIds.length > 0 ||
    group.rfmSegments.length > 0 ||
    group.clvSegments.length > 0 ||
    group.upliftSegments.length > 0 ||
    group.daysSinceLastOrder.trim() !== "" ||
    group.dealStageIds.length > 0 ||
    group.customFields.length > 0 ||
    group.groups.length > 0
  );
}

export const segmentFormSchema = (t: ValidationT) => {
  const customFieldRowSchema: z.ZodType<SegmentCustomFieldFormValue> = z
    .object({
      id: z.string(),
      key: z.string().trim().min(1, t("required")),
      operator: z
        .string()
        .refine(
          (value) =>
            (SEGMENT_CUSTOM_FIELD_OPERATOR_LIST as readonly string[]).includes(
              value,
            ),
          t("required"),
        ),
      value: z
        .string()
        .max(
          LIMITS.segmentCustomFieldValueMaxLength,
          t("tooLong", { max: LIMITS.segmentCustomFieldValueMaxLength }),
        ),
    })
    .superRefine((row, ctx) => {
      if (operatorRequiresValue(row.operator) && row.value.trim() === "") {
        ctx.addIssue({
          code: "custom",
          path: ["value"],
          message: t("required"),
        });
      }
    });

  const daysSinceLastOrderSchema = z
    .string()
    .trim()
    .refine(
      (value) =>
        value === "" ||
        (/^\d+$/.test(value) &&
          Number(value) >= 0 &&
          Number(value) <= LIMITS.segmentDaysSinceLastOrderMax),
      t("invalidNumber"),
    );

  const groupSchema: z.ZodType<SegmentGroupFormValues> = z.lazy(() =>
    z.object({
      id: z.string(),
      match: z.enum([SEGMENT_MATCH_MODES.all, SEGMENT_MATCH_MODES.any]),
      ownerUserIds: z.array(z.string()),
      countryCodes: z.array(z.string()),
      tagIds: z.array(z.string()),
      rfmSegments: z.array(z.string()),
      clvSegments: z.array(z.string()),
      upliftSegments: z.array(z.string()),
      daysSinceLastOrder: daysSinceLastOrderSchema,
      dealStageIds: z.array(z.string()),
      customFields: z.array(customFieldRowSchema),
      groups: z.array(groupSchema),
    }),
  );

  function validateChildGroups(
    group: SegmentGroupFormValues,
    path: (string | number)[],
    ctx: z.RefinementCtx,
  ) {
    group.groups.forEach((child, index) => {
      const childPath = [...path, "groups", index];
      if (!hasGroupCriterion(child)) {
        ctx.addIssue({
          code: "custom",
          path: childPath,
          message: t("segmentGroupEmpty"),
        });
      }
      validateChildGroups(child, childPath, ctx);
    });
  }

  return z
    .object({
      name: required(t, LIMITS.segmentNameMaxLength),
      root: groupSchema,
    })
    .superRefine((values, ctx) => {
      validateChildGroups(values.root, ["root"], ctx);
    }) as z.ZodType<SegmentFormValues, SegmentFormValues>;
};
