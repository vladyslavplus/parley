import { toNumber } from "@/features/campaigns/types";
import type { MlSettings } from "@/features/insights/types";

// Every setting the ML settings form can change, in display order.
export const ML_SETTING_FIELDS = [
  "mlEnabled",
  "activeUpliftVersion",
  "activeClvVersion",
  "contactCost",
  "defaultConversionValue",
] as const;

export type MlSettingField = (typeof ML_SETTING_FIELDS)[number];

export interface MlConflictResolution {
  // The admin's raw switch draft: null when untouched, so the switch follows
  // the reloaded server value; a touched state is kept.
  desiredEnabled: boolean | null;
  // The version to send with the next save: the one the server holds now.
  version: number;
  // The settings that changed on the server since the form was loaded.
  changedFields: MlSettingField[];
  // The reloaded server snapshot, to name each changed setting's value.
  server: MlSettings;
}

function nullableAmount(
  value: number | string | null | undefined,
): number | null {
  return value === null || value === undefined ? null : toNumber(value);
}

function fieldChanged(
  field: MlSettingField,
  base: MlSettings,
  reloaded: MlSettings,
): boolean {
  switch (field) {
    case "mlEnabled":
      return base.mlEnabled !== reloaded.mlEnabled;
    case "activeUpliftVersion":
      return base.activeUpliftVersion !== reloaded.activeUpliftVersion;
    case "activeClvVersion":
      return base.activeClvVersion !== reloaded.activeClvVersion;
    case "contactCost":
      return toNumber(base.contactCost) !== toNumber(reloaded.contactCost);
    case "defaultConversionValue":
      return (
        nullableAmount(base.defaultConversionValue) !==
        nullableAmount(reloaded.defaultConversionValue)
      );
  }
}

// Resolves a 409 version conflict on the ML settings form. The reloaded
// version replaces the stale one and every setting that changed elsewhere is
// reported with the server's current value. Only the admin's raw drafts are
// kept: an untouched field stays untouched and follows the reloaded server.
export function resolveMlConflict(
  base: MlSettings,
  reloaded: MlSettings,
  desiredEnabled: boolean | null,
): MlConflictResolution {
  return {
    desiredEnabled,
    version: toNumber(reloaded.version),
    changedFields: ML_SETTING_FIELDS.filter((field) =>
      fieldChanged(field, base, reloaded),
    ),
    server: reloaded,
  };
}
