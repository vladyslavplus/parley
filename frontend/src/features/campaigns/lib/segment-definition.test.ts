import { describe, expect, it } from "vitest";

import {
  definitionFromValues,
  valuesFromDefinition,
} from "@/features/campaigns/lib/segment-definition";

describe("segment definition CLV segments", () => {
  it("keeps CLV segments when converting form values to a definition and back", () => {
    const definition = definitionFromValues(
      {
        ownerUserIds: ["u-1"],
        countryCodes: ["UA"],
        tagIds: ["t-1"],
        clvSegments: ["high_value_active", "low_value_at_risk"],
        daysSinceLastOrder: "30",
      },
      ["champions"],
    );

    expect(definition.clvSegments).toEqual([
      "high_value_active",
      "low_value_at_risk",
    ]);
    expect(definition.rfmSegments).toEqual(["champions"]);

    const values = valuesFromDefinition("Active buyers", definition);
    expect(values.clvSegments).toEqual([
      "high_value_active",
      "low_value_at_risk",
    ]);
  });

  it("defaults missing CLV segments to an empty list", () => {
    const values = valuesFromDefinition("Everyone", undefined);
    expect(values.clvSegments).toEqual([]);
    expect(
      definitionFromValues({
        ownerUserIds: [],
        countryCodes: [],
        tagIds: [],
        clvSegments: [],
        daysSinceLastOrder: "",
      }).clvSegments,
    ).toEqual([]);
  });
});
