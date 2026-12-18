import {
  operatorRequiresValue,
  SEGMENT_MATCH_MODES,
  type SegmentDefinition,
  type SegmentMatchMode,
} from "@/features/campaigns/types";

export interface SegmentCustomFieldFormValue {
  // Stable client key for React list keys; never sent to the API.
  id: string;
  key: string;
  operator: string;
  value: string;
}

export interface SegmentGroupFormValues {
  // Stable client key for React list keys; never sent to the API.
  id: string;
  match: SegmentMatchMode;
  ownerUserIds: string[];
  countryCodes: string[];
  tagIds: string[];
  rfmSegments: string[];
  clvSegments: string[];
  upliftSegments: string[];
  daysSinceLastOrder: string;
  dealStageIds: string[];
  customFields: SegmentCustomFieldFormValue[];
  groups: SegmentGroupFormValues[];
}

export interface SegmentFormValues {
  name: string;
  root: SegmentGroupFormValues;
}

export interface CompleteCustomFieldFilter {
  key: string;
  operator: string;
  value: string | null;
}

// Every field present, so it fits both the request body and the read model.
export interface CompleteDefinition {
  match: SegmentMatchMode;
  ownerUserIds: string[];
  countryCodes: string[];
  tagIds: string[];
  rfmSegments: string[];
  clvSegments: string[];
  upliftSegments: string[];
  daysSinceLastOrder: number | null;
  dealStageIds: string[];
  customFields: CompleteCustomFieldFilter[];
  groups: CompleteDefinition[];
}

let nextLocalId = 0;

function createLocalId(prefix: string): string {
  nextLocalId += 1;
  return `${prefix}-${nextLocalId}`;
}

export function createEmptyCustomFieldRow(): SegmentCustomFieldFormValue {
  return {
    id: createLocalId("segment-field"),
    key: "",
    operator: "",
    value: "",
  };
}

export function createEmptyGroup(
  match: SegmentMatchMode = SEGMENT_MATCH_MODES.all,
): SegmentGroupFormValues {
  return {
    id: createLocalId("segment-group"),
    match,
    ownerUserIds: [],
    countryCodes: [],
    tagIds: [],
    rfmSegments: [],
    clvSegments: [],
    upliftSegments: [],
    daysSinceLastOrder: "",
    dealStageIds: [],
    customFields: [],
    groups: [],
  };
}

function parseDays(value: string): number | null {
  const days = value.trim();
  if (days === "") return null;
  const parsed = Number(days);
  return Number.isFinite(parsed) ? parsed : null;
}

function hasCustomFieldValue(row: SegmentCustomFieldFormValue): boolean {
  return (
    row.key.trim() !== "" &&
    row.operator.trim() !== "" &&
    (!operatorRequiresValue(row.operator) || row.value.trim() !== "")
  );
}

function isPreviewGroupActive(group: CompleteDefinition): boolean {
  return (
    group.ownerUserIds.length > 0 ||
    group.countryCodes.length > 0 ||
    group.tagIds.length > 0 ||
    group.rfmSegments.length > 0 ||
    group.clvSegments.length > 0 ||
    group.upliftSegments.length > 0 ||
    group.daysSinceLastOrder !== null ||
    group.dealStageIds.length > 0 ||
    group.customFields.length > 0 ||
    group.groups.length > 0
  );
}

function convertGroup(
  group: SegmentGroupFormValues,
  preview: boolean,
): CompleteDefinition {
  const customFields = group.customFields
    .filter((row) => !preview || hasCustomFieldValue(row))
    .map((row) => ({
      key: row.key.trim(),
      operator: row.operator.trim(),
      value: operatorRequiresValue(row.operator) ? row.value.trim() : null,
    }));

  const convertedGroups = group.groups.map((child) =>
    convertGroup(child, preview),
  );
  const groups = preview
    ? convertedGroups.filter(isPreviewGroupActive)
    : convertedGroups;

  return {
    match: group.match,
    ownerUserIds: [...group.ownerUserIds],
    countryCodes: [...group.countryCodes],
    tagIds: [...group.tagIds],
    rfmSegments: [...group.rfmSegments],
    clvSegments: [...group.clvSegments],
    upliftSegments: [...group.upliftSegments],
    daysSinceLastOrder: parseDays(group.daysSinceLastOrder),
    dealStageIds: [...group.dealStageIds],
    customFields,
    groups,
  };
}

// Recursive conversion of one rule group, including every row as filled in.
export function definitionFromGroup(
  group: SegmentGroupFormValues,
): CompleteDefinition {
  return convertGroup(group, false);
}

type SegmentFormInput = SegmentFormValues | Pick<SegmentFormValues, "root">;

// Full conversion for submit; the form schema and the server validate it.
export function definitionFromValues(
  values: SegmentFormInput,
): CompleteDefinition {
  return definitionFromGroup(values.root);
}

// Conversion for the live count preview: incomplete draft rows and empty draft
// groups are omitted so the preview stays valid while the user is still typing.
export function previewDefinitionFromValues(
  values: SegmentFormInput,
): CompleteDefinition {
  return convertGroup(values.root, true);
}

export function countSegmentNodes(group: SegmentGroupFormValues): number {
  return (
    1 +
    group.groups.reduce((total, child) => total + countSegmentNodes(child), 0)
  );
}

function valuesFromGroup(
  definition: SegmentDefinition | null | undefined,
): SegmentGroupFormValues {
  return {
    id: createLocalId("segment-group"),
    match:
      definition?.match === SEGMENT_MATCH_MODES.any
        ? SEGMENT_MATCH_MODES.any
        : SEGMENT_MATCH_MODES.all,
    ownerUserIds: [...(definition?.ownerUserIds ?? [])],
    countryCodes: [...(definition?.countryCodes ?? [])],
    tagIds: [...(definition?.tagIds ?? [])],
    rfmSegments: [...(definition?.rfmSegments ?? [])],
    clvSegments: [...(definition?.clvSegments ?? [])],
    upliftSegments: [...(definition?.upliftSegments ?? [])],
    daysSinceLastOrder:
      definition?.daysSinceLastOrder === null ||
      definition?.daysSinceLastOrder === undefined
        ? ""
        : String(definition.daysSinceLastOrder),
    dealStageIds: [...(definition?.dealStageIds ?? [])],
    customFields: (definition?.customFields ?? []).map((filter) => ({
      id: createLocalId("segment-field"),
      key: filter.key ?? "",
      operator: filter.operator ?? "",
      value: filter.value ?? "",
    })),
    groups: (definition?.groups ?? []).map(valuesFromGroup),
  };
}

export function valuesFromDefinition(
  name: string,
  definition: SegmentDefinition | null | undefined,
): SegmentFormValues {
  return {
    name,
    root: valuesFromGroup(definition),
  };
}

export function normalizeCountryCode(input: string): string | null {
  const code = input.trim().toUpperCase();
  return /^[A-Z]{2}$/.test(code) ? code : null;
}
