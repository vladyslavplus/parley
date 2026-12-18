import { CUSTOM_FIELD_TYPES } from "@/features/crm/types";
import type { Schemas } from "@/lib/api/schemas";

export type Template = Schemas["TemplateView"];
export type TemplateSummary = Schemas["TemplateSummaryView"];
export type TemplatePage = Schemas["KeysetCursorPageOfTemplateSummaryView"];
export type TemplatePreview = Schemas["TemplatePreviewView"];

export type Segment = Schemas["SegmentView"];
export type SegmentSummary = Schemas["SegmentSummaryView"];
export type SegmentPage = Schemas["KeysetCursorPageOfSegmentSummaryView"];
export type SegmentPreview = Schemas["SegmentPreviewView"];
export type SegmentDefinition = Schemas["SegmentDefinition"];
export type SegmentDefinitionRequest = Schemas["SegmentDefinitionRequest"];
export type SegmentCustomFieldFilter = Schemas["SegmentCustomFieldFilter"];
export type SegmentCustomFieldFilterRequest =
  Schemas["SegmentCustomFieldFilterRequest"];

export const SEGMENT_MATCH_MODES = {
  all: "all",
  any: "any",
} as const;
export type SegmentMatchMode =
  (typeof SEGMENT_MATCH_MODES)[keyof typeof SEGMENT_MATCH_MODES];
export const SEGMENT_MATCH_MODE_LIST = [
  SEGMENT_MATCH_MODES.all,
  SEGMENT_MATCH_MODES.any,
] as const;

export const SEGMENT_CUSTOM_FIELD_OPERATORS = {
  eq: "eq",
  neq: "neq",
  contains: "contains",
  gt: "gt",
  gte: "gte",
  lt: "lt",
  lte: "lte",
  isSet: "is_set",
  isNotSet: "is_not_set",
} as const;
export type SegmentCustomFieldOperator =
  (typeof SEGMENT_CUSTOM_FIELD_OPERATORS)[keyof typeof SEGMENT_CUSTOM_FIELD_OPERATORS];
export const SEGMENT_CUSTOM_FIELD_OPERATOR_LIST = Object.values(
  SEGMENT_CUSTOM_FIELD_OPERATORS,
) as readonly SegmentCustomFieldOperator[];

const { eq, neq, contains, gt, gte, lt, lte, isSet, isNotSet } =
  SEGMENT_CUSTOM_FIELD_OPERATORS;

const OPERATORS_BY_FIELD_TYPE: Record<
  string,
  readonly SegmentCustomFieldOperator[]
> = {
  [CUSTOM_FIELD_TYPES.text]: [eq, neq, contains, isSet, isNotSet],
  [CUSTOM_FIELD_TYPES.number]: [eq, neq, gt, gte, lt, lte, isSet, isNotSet],
  [CUSTOM_FIELD_TYPES.date]: [eq, neq, gt, gte, lt, lte, isSet, isNotSet],
  [CUSTOM_FIELD_TYPES.boolean]: [eq, neq, isSet, isNotSet],
  [CUSTOM_FIELD_TYPES.select]: [eq, neq, isSet, isNotSet],
};

// The operators a contact custom field of this type accepts, in menu order.
export function operatorsForFieldType(
  fieldType: string,
): readonly SegmentCustomFieldOperator[] {
  return OPERATORS_BY_FIELD_TYPE[fieldType] ?? [];
}

// True when the operator compares against a value; `is_set`/`is_not_set` do not.
export function operatorRequiresValue(operator: string): boolean {
  return operator !== isSet && operator !== isNotSet;
}

export type Campaign = Schemas["CampaignView"];
export type CampaignReview = Schemas["CampaignReviewView"];
export type CampaignProgress = Schemas["CampaignProgressView"];
export type CampaignResults = Schemas["CampaignResultsView"];
export type CampaignResultsArm = Schemas["CampaignResultsArmView"];
export type CampaignResultCharts = Schemas["CampaignResultChartsView"];
export type CampaignResultChartPoint = Schemas["CampaignResultChartPoint"];
export type CampaignResultChartDecile = Schemas["CampaignResultChartDecile"];
export type CampaignRecipient = Schemas["CampaignRecipientView"];
export type CampaignRecipientPage =
  Schemas["KeysetCursorPageOfCampaignRecipientView"];

export type Suppression = Schemas["SuppressionView"];
export type SuppressionPage = Schemas["KeysetCursorPageOfSuppressionView"];
export type DeliveryWebhookConfig = Schemas["DeliveryWebhookConfigView"];
export type DeliveryWebhookSecret = Schemas["DeliveryWebhookSecretView"];

export const SUPPRESSION_REASONS = {
  unsubscribed: "unsubscribed",
  manual: "manual",
  hardBounce: "hard_bounce",
  complaint: "complaint",
} as const;
export type SuppressionReason =
  (typeof SUPPRESSION_REASONS)[keyof typeof SUPPRESSION_REASONS];
export const SUPPRESSION_REASON_LIST = Object.values(SUPPRESSION_REASONS);

// Only manual entries and hard bounces can be lifted; unsubscribes and
// complaints are permanent for the address.
export const REMOVABLE_SUPPRESSION_REASONS = [
  SUPPRESSION_REASONS.manual,
  SUPPRESSION_REASONS.hardBounce,
] as const;

export function isRemovableSuppressionReason(reason: string): boolean {
  return (REMOVABLE_SUPPRESSION_REASONS as readonly string[]).includes(reason);
}

export const SUPPRESSION_SORTS = ["suppressed_at", "email"] as const;
export type SuppressionSort = (typeof SUPPRESSION_SORTS)[number];

export interface SuppressionFilters {
  q?: string;
  reason?: string;
  sort?: string;
  order?: string;
  after?: string | null;
  limit?: number;
}

// The conversion of a recipient whose outcome the viewer may not see.
export const CONVERSION_NOT_VISIBLE = "not_visible";

// The contact was deleted after the campaign: its outcome is hidden.
export const CONVERSION_DELETED = "deleted";

// Server-computed verdict of a campaign result; the UI only chooses wording.
// `tooEarly` is also the fallback for a value the UI does not know.
export const RESULT_VERDICTS = {
  measurableLift: "measurable_lift",
  harmful: "harmful",
  noMeasurableEffect: "no_measurable_effect",
  tooEarly: "too_early",
  unreliable: "unreliable",
} as const;

// Who created a campaign (`source` of the results). Demo campaigns were
// seeded from a historic dataset and never sent an email.
export const CAMPAIGN_SOURCES = {
  user: "user",
  demoSeed: "demo_seed",
} as const;
export type ResultVerdict =
  (typeof RESULT_VERDICTS)[keyof typeof RESULT_VERDICTS];

// `awaiting_final`: the window has closed, the final figures are not computed.
export const WINDOW_STATES = {
  notStarted: "not_started",
  open: "open",
  awaitingFinal: "awaiting_final",
  closed: "closed",
} as const;
export type CampaignSummary = Schemas["CampaignSummaryView"];
export type CampaignPage = Schemas["KeysetCursorPageOfCampaignSummaryView"];

export interface CampaignFilters {
  q?: string;
  status?: string;
  sort?: string;
  order?: string;
  limit?: number;
  after?: string | null;
}

export const TARGETING_MODES = [
  "all",
  "top_uplift",
  "top_rfm",
  "top_expected_value",
] as const;
export type TargetingMode = (typeof TARGETING_MODES)[number];

export const CAMPAIGN_STATUSES = {
  draft: "draft",
  preparing: "preparing",
  ready: "ready",
  sending: "sending",
  paused: "paused",
  completed: "completed",
  cancelled: "cancelled",
  failed: "failed",
} as const;
export type CampaignStatus =
  (typeof CAMPAIGN_STATUSES)[keyof typeof CAMPAIGN_STATUSES];
export const CAMPAIGN_STATUS_LIST = Object.values(CAMPAIGN_STATUSES);

export const TEMPLATE_LOCALES = ["en", "uk"] as const;
export type TemplateLocale = (typeof TEMPLATE_LOCALES)[number];

// The only variables a template may reference (enforced by the server).
export const TEMPLATE_VARIABLES = [
  "contact.first_name",
  "contact.last_name",
  "company.name",
  "unsubscribe_url",
] as const;

// Liquid tags and filters the server allows; shown in the editor help.
export const TEMPLATE_TAGS = [
  "if / elsif / else / endif",
  "unless / endunless",
  "case / when / endcase",
  "for / endfor / break / continue / cycle",
  "raw / endraw",
  "comment / endcomment",
] as const;
export const TEMPLATE_FILTERS = [
  "default",
  "escape",
  "upcase",
  "downcase",
  "capitalize",
  "strip",
  "truncate",
  "truncatewords",
  "date",
] as const;

export interface TemplateFilters {
  q?: string;
  limit?: number;
  after?: string | null;
}

export interface SegmentFilters {
  q?: string;
  limit?: number;
  after?: string | null;
}

export function toNumber(value: number | string | null | undefined): number {
  if (value === null || value === undefined) return 0;
  return typeof value === "number" ? value : Number(value);
}
