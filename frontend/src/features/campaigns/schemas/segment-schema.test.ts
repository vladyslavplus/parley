import { describe, expect, it } from "vitest";

import {
  createEmptyGroup,
  type SegmentFormValues,
} from "@/features/campaigns/lib/segment-definition";
import { segmentFormSchema } from "@/features/campaigns/schemas/segment-schema";
import type { ValidationKey } from "@/lib/validation/fields";

const t = (key: ValidationKey) => key;

function valuesWithRoot(
  root: ReturnType<typeof createEmptyGroup>,
): SegmentFormValues {
  return { name: "Segment", root };
}

describe("segmentFormSchema", () => {
  it("accepts nested groups and custom field operators without a value", () => {
    const root = {
      ...createEmptyGroup("all"),
      daysSinceLastOrder: "0",
      customFields: [{ id: "1", key: "vip", operator: "is_set", value: "" }],
      groups: [
        {
          ...createEmptyGroup("any"),
          tagIds: ["tag-1"],
        },
      ],
    };
    const result = segmentFormSchema(t).safeParse(valuesWithRoot(root));
    expect(result.success).toBe(true);
  });

  it("rejects an empty child group", () => {
    const root = {
      ...createEmptyGroup("all"),
      groups: [createEmptyGroup("any")],
    };
    const result = segmentFormSchema(t).safeParse(valuesWithRoot(root));
    expect(result.success).toBe(false);
    if (!result.success) {
      expect(result.error.issues[0]?.message).toBe("segmentGroupEmpty");
      expect(result.error.issues[0]?.path).toEqual(["root", "groups", 0]);
    }
  });

  it("requires a field, operator and value when the operator compares", () => {
    const missingValue = {
      ...createEmptyGroup("all"),
      customFields: [{ id: "1", key: "note", operator: "eq", value: "  " }],
    };
    const invalid = segmentFormSchema(t).safeParse(
      valuesWithRoot(missingValue),
    );
    expect(invalid.success).toBe(false);

    const missingKey = {
      ...createEmptyGroup("all"),
      customFields: [{ id: "1", key: "", operator: "eq", value: "x" }],
    };
    expect(
      segmentFormSchema(t).safeParse(valuesWithRoot(missingKey)).success,
    ).toBe(false);

    const badOperator = {
      ...createEmptyGroup("all"),
      customFields: [{ id: "1", key: "note", operator: "nope", value: "x" }],
    };
    expect(
      segmentFormSchema(t).safeParse(valuesWithRoot(badOperator)).success,
    ).toBe(false);
  });

  it("rejects days outside the allowed range", () => {
    const root = { ...createEmptyGroup("all"), daysSinceLastOrder: "3651" };
    expect(segmentFormSchema(t).safeParse(valuesWithRoot(root)).success).toBe(
      false,
    );
  });
});
