import { describe, expect, it } from "vitest";

import {
  countSegmentNodes,
  createEmptyGroup,
  definitionFromValues,
  previewDefinitionFromValues,
  valuesFromDefinition,
  type SegmentFormValues,
} from "@/features/campaigns/lib/segment-definition";
import {
  operatorRequiresValue,
  operatorsForFieldType,
  SEGMENT_CUSTOM_FIELD_OPERATORS,
} from "@/features/campaigns/types";

function formWithRoot(
  root: ReturnType<typeof createEmptyGroup>,
): SegmentFormValues {
  return { name: "Active buyers", root };
}

describe("segment definition conversion", () => {
  it("round-trips recursive AND/OR groups and every filter dimension", () => {
    const root = {
      ...createEmptyGroup("any"),
      ownerUserIds: ["u-1"],
      countryCodes: ["UA"],
      tagIds: ["t-1"],
      rfmSegments: ["champions"],
      clvSegments: ["high_value_active"],
      upliftSegments: ["persuadable"],
      daysSinceLastOrder: "30",
      dealStageIds: ["stage-1"],
      customFields: [
        {
          id: "row-1",
          key: "note",
          operator: "contains",
          value: "vip",
        },
        {
          id: "row-2",
          key: "vip",
          operator: "is_not_set",
          value: "stale",
        },
      ],
      groups: [
        {
          ...createEmptyGroup("all"),
          customFields: [
            {
              id: "row-3",
              key: "score",
              operator: "gte",
              value: "10",
            },
          ],
          groups: [
            {
              ...createEmptyGroup("any"),
              tagIds: ["t-2"],
            },
          ],
        },
      ],
    };
    const definition = definitionFromValues(formWithRoot(root));

    expect(definition.match).toBe("any");
    expect(definition.rfmSegments).toEqual(["champions"]);
    expect(definition.clvSegments).toEqual(["high_value_active"]);
    expect(definition.upliftSegments).toEqual(["persuadable"]);
    expect(definition.dealStageIds).toEqual(["stage-1"]);
    expect(definition.customFields).toEqual([
      { key: "note", operator: "contains", value: "vip" },
      { key: "vip", operator: "is_not_set", value: null },
    ]);
    expect(definition.groups).toHaveLength(1);
    expect(definition.groups[0].match).toBe("all");
    expect(definition.groups[0].customFields).toEqual([
      { key: "score", operator: "gte", value: "10" },
    ]);
    expect(definition.groups[0].groups[0].match).toBe("any");
    expect(definition.groups[0].groups[0].tagIds).toEqual(["t-2"]);

    const values = valuesFromDefinition("Active buyers", definition);
    expect(values.name).toBe("Active buyers");
    expect(values.root.match).toBe("any");
    expect(values.root.rfmSegments).toEqual(["champions"]);
    expect(values.root.upliftSegments).toEqual(["persuadable"]);
    expect(values.root.dealStageIds).toEqual(["stage-1"]);
    expect(values.root.daysSinceLastOrder).toBe("30");
    expect(
      values.root.customFields.map(({ key, operator, value }) => ({
        key,
        operator,
        value,
      })),
    ).toEqual([
      { key: "note", operator: "contains", value: "vip" },
      { key: "vip", operator: "is_not_set", value: "" },
    ]);
    expect(values.root.groups[0].match).toBe("all");
    expect(values.root.groups[0].groups[0].match).toBe("any");
    expect(values.root.groups[0].groups[0].tagIds).toEqual(["t-2"]);
    expect(definitionFromValues(values)).toEqual(definition);
  });

  it("defaults missing arrays to empty lists and match to all", () => {
    const values = valuesFromDefinition("Everyone", undefined);
    expect(values.root.match).toBe("all");
    expect(values.root.ownerUserIds).toEqual([]);
    expect(values.root.countryCodes).toEqual([]);
    expect(values.root.tagIds).toEqual([]);
    expect(values.root.rfmSegments).toEqual([]);
    expect(values.root.clvSegments).toEqual([]);
    expect(values.root.upliftSegments).toEqual([]);
    expect(values.root.dealStageIds).toEqual([]);
    expect(values.root.customFields).toEqual([]);
    expect(values.root.groups).toEqual([]);
    expect(values.root.daysSinceLastOrder).toBe("");

    const hydrated = valuesFromDefinition("Minimal", {});
    expect(hydrated.root.match).toBe("all");
    expect(hydrated.root.groups).toEqual([]);
  });

  it("omits incomplete draft custom fields and empty draft groups from the preview", () => {
    const root = {
      ...createEmptyGroup("all"),
      customFields: [
        { id: "r1", key: "note", operator: "eq", value: "a" },
        { id: "r2", key: "", operator: "eq", value: "x" },
        { id: "r3", key: "note", operator: "eq", value: "   " },
        { id: "r4", key: "vip", operator: "is_set", value: "" },
      ],
      groups: [
        createEmptyGroup("any"),
        {
          ...createEmptyGroup("any"),
          customFields: [{ id: "r5", key: "score", operator: "gt", value: "" }],
        },
        {
          ...createEmptyGroup("any"),
          tagIds: ["t-1"],
          groups: [createEmptyGroup("all")],
        },
      ],
    };
    const preview = previewDefinitionFromValues(formWithRoot(root));

    expect(preview.customFields).toEqual([
      { key: "note", operator: "eq", value: "a" },
      { key: "vip", operator: "is_set", value: null },
    ]);
    expect(preview.groups).toHaveLength(1);
    expect(preview.groups[0].tagIds).toEqual(["t-1"]);
    expect(preview.groups[0].groups).toEqual([]);

    const submitted = definitionFromValues(formWithRoot(root));
    expect(submitted.customFields).toHaveLength(4);
    expect(submitted.groups).toHaveLength(3);
  });

  it("counts every group node in the tree, including the root", () => {
    const root = {
      ...createEmptyGroup("all"),
      groups: [
        createEmptyGroup("any"),
        {
          ...createEmptyGroup("any"),
          groups: [createEmptyGroup("all"), createEmptyGroup("all")],
        },
      ],
    };
    expect(countSegmentNodes(createEmptyGroup())).toBe(1);
    expect(countSegmentNodes(root)).toBe(5);
  });
});

describe("segment custom field operators", () => {
  it("filters operators by field type", () => {
    expect(operatorsForFieldType("text")).toEqual([
      SEGMENT_CUSTOM_FIELD_OPERATORS.eq,
      SEGMENT_CUSTOM_FIELD_OPERATORS.neq,
      SEGMENT_CUSTOM_FIELD_OPERATORS.contains,
      SEGMENT_CUSTOM_FIELD_OPERATORS.isSet,
      SEGMENT_CUSTOM_FIELD_OPERATORS.isNotSet,
    ]);
    expect(operatorsForFieldType("number")).toContain(
      SEGMENT_CUSTOM_FIELD_OPERATORS.gte,
    );
    expect(operatorsForFieldType("date")).toContain(
      SEGMENT_CUSTOM_FIELD_OPERATORS.lt,
    );
    expect(operatorsForFieldType("boolean")).not.toContain(
      SEGMENT_CUSTOM_FIELD_OPERATORS.contains,
    );
    expect(operatorsForFieldType("select")).toEqual([
      SEGMENT_CUSTOM_FIELD_OPERATORS.eq,
      SEGMENT_CUSTOM_FIELD_OPERATORS.neq,
      SEGMENT_CUSTOM_FIELD_OPERATORS.isSet,
      SEGMENT_CUSTOM_FIELD_OPERATORS.isNotSet,
    ]);
    expect(operatorsForFieldType("unknown")).toEqual([]);
  });

  it("knows which operators need a value", () => {
    expect(operatorRequiresValue(SEGMENT_CUSTOM_FIELD_OPERATORS.eq)).toBe(true);
    expect(operatorRequiresValue(SEGMENT_CUSTOM_FIELD_OPERATORS.isSet)).toBe(
      false,
    );
    expect(operatorRequiresValue(SEGMENT_CUSTOM_FIELD_OPERATORS.isNotSet)).toBe(
      false,
    );
  });
});
