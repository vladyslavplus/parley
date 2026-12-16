import { describe, expect, it } from "vitest";

import { resolveMlConflict } from "@/features/insights/lib/ml-conflict";
import type { MlSettings } from "@/features/insights/types";

const base: MlSettings = {
  mlEnabled: true,
  activeUpliftVersion: "uplift-1",
  activeClvVersion: "clv-1",
  version: 1,
  effectiveUpliftVersion: "uplift-1",
  effectiveClvVersion: "clv-1",
  contactCost: "2.5",
  defaultConversionValue: "15",
  currency: "USD",
};

describe("ML settings version conflict", () => {
  it("takes the reloaded version and reports no changes when values match", () => {
    const reloaded: MlSettings = {
      ...base,
      version: "2",
      // Numeric strings and numbers that mean the same value are equal.
      contactCost: 2.5,
      defaultConversionValue: 15,
    };

    const resolution = resolveMlConflict(base, reloaded, null);

    expect(resolution.version).toBe(2);
    expect(resolution.changedFields).toEqual([]);
    expect(resolution.desiredEnabled).toBeNull();
    expect(resolution.server).toBe(reloaded);
  });

  it("reports every setting that changed elsewhere and keeps the raw switch draft", () => {
    const reloaded: MlSettings = {
      ...base,
      mlEnabled: false,
      activeUpliftVersion: null,
      activeClvVersion: "clv-2",
      version: 2,
      contactCost: 3,
      defaultConversionValue: null,
    };

    const resolution = resolveMlConflict(base, reloaded, true);

    expect(resolution.version).toBe(2);
    expect(resolution.changedFields).toEqual([
      "mlEnabled",
      "activeUpliftVersion",
      "activeClvVersion",
      "contactCost",
      "defaultConversionValue",
    ]);
    expect(resolution.desiredEnabled).toBe(true);
    expect(resolution.server).toBe(reloaded);
  });
});
