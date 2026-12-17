import type { BadgeTone } from "@/components/ui/badge";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import type { ScoringFreshness, ScoringModel } from "@/features/insights/types";

// Scoring vocabulary: model provenance, run status, the ML status of the
// priority list and the message key that explains each one. Unknown codes map
// to null, so nothing is printed raw.

export const PROVENANCE_KEYS = {
  public_dataset: {
    key: "provenance.publicDataset",
    loud: false,
    tone: "neutral",
  },
  semi_synthetic: {
    key: "provenance.semiSynthetic",
    loud: false,
    tone: "neutral",
  },
  org_orders: { key: "provenance.orgOrders", loud: false, tone: "info" },
  stub: { key: "provenance.stub", loud: true, tone: "warning" },
} as const;

export type ProvenanceCode = keyof typeof PROVENANCE_KEYS;

// The uplift learners the scoring service reports, mapped to the message key of
// their label and hint (`insights.scoring.learners`). Other kinds have none.
export const LEARNER_KEYS = {
  s_learner: "sLearner",
  t_learner: "tLearner",
  x_learner: "xLearner",
  dr_learner: "drLearner",
  ensemble: "ensemble",
  s_learner_isotonic: "sLearnerIsotonic",
  t_learner_isotonic: "tLearnerIsotonic",
} as const;

export type LearnerKey = (typeof LEARNER_KEYS)[keyof typeof LEARNER_KEYS];

export const SCORING_RUN_STATUSES = [
  "queued",
  "running",
  "completed",
  "failed",
] as const;

export type FreshnessKey =
  | "freshness.mlDisabled"
  | "freshness.noModel"
  | "freshness.running"
  | "freshness.neverScored"
  | "freshness.staleModelChanged"
  | "freshness.staleOrdersChanged"
  | "freshness.staleAge"
  | "freshness.fresh"
  | "freshness.unknown";

export interface FreshnessMeta {
  key: FreshnessKey;
  tone: BadgeTone;
}

// The closed freshness vocabulary of the API, mapped to its message key and
// badge tone. Raw server codes are never shown.
export const SCORING_FRESHNESS: Record<ScoringFreshness, FreshnessMeta> = {
  ml_disabled: { key: "freshness.mlDisabled", tone: "neutral" },
  no_model: { key: "freshness.noModel", tone: "neutral" },
  running: { key: "freshness.running", tone: "info" },
  never_scored: { key: "freshness.neverScored", tone: "warning" },
  stale_model_changed: {
    key: "freshness.staleModelChanged",
    tone: "warning",
  },
  stale_orders_changed: {
    key: "freshness.staleOrdersChanged",
    tone: "warning",
  },
  stale_age: { key: "freshness.staleAge", tone: "warning" },
  fresh: { key: "freshness.fresh", tone: "success" },
};

const UNKNOWN_FRESHNESS: FreshnessMeta = {
  key: "freshness.unknown",
  tone: "neutral",
};

export function freshnessMeta(freshness: string): FreshnessMeta {
  return own(SCORING_FRESHNESS, freshness) ?? UNKNOWN_FRESHNESS;
}

// Which freshness states deserve a badge beside the priority list header: a
// run in progress, a stale or missing score, or a fresh score with its age.
export function showsPriorityFreshness(
  freshness: string | undefined,
  lastCompletedAt: string | null | undefined,
): boolean {
  if (freshness === "fresh") return Boolean(lastCompletedAt);
  return (
    freshness === "running" ||
    freshness === "never_scored" ||
    freshness === "stale_model_changed" ||
    freshness === "stale_orders_changed" ||
    freshness === "stale_age"
  );
}

// The ML status the priority list reports; `ready` needs no explanation.
export const ML_STATUS_KEYS = {
  disabled: "mlStatus.disabled",
  no_model: "mlStatus.noModel",
  no_scores: "mlStatus.noScores",
} as const;

export const SCORING_ERROR_KEYS = {
  [ERROR_CODES.scoringMlDisabled]: "errors.mlDisabled",
  [ERROR_CODES.scoringRunInProgress]: "errors.runInProgress",
  [ERROR_CODES.scoringKindUnknown]: "errors.kindUnknown",
  [ERROR_CODES.scoringRunNotFound]: "errors.runNotFound",
  [ERROR_CODES.scoringServiceUnavailable]: "errors.serviceUnavailable",
  [ERROR_CODES.scoringServiceRejected]: "errors.serviceRejected",
  [ERROR_CODES.scoringModelUnavailable]: "errors.modelUnavailable",
  [ERROR_CODES.scoringModelMismatch]: "errors.modelMismatch",
  [ERROR_CODES.scoringTooManyRejected]: "errors.tooManyRejected",
  [ERROR_CODES.scoringRunFailed]: "errors.runFailed",
  [ERROR_CODES.scoringCancelled]: "errors.cancelled",
  [ERROR_CODES.scoringRunAbandoned]: "errors.runAbandoned",
} as const;

export type ScoringErrorKey =
  (typeof SCORING_ERROR_KEYS)[keyof typeof SCORING_ERROR_KEYS];

export const CLV_REFIT_ERROR_KEYS = {
  [ERROR_CODES.clvRefitMlDisabled]: "errors.clvRefitMlDisabled",
  [ERROR_CODES.clvRefitAlreadyRunning]: "errors.clvRefitAlreadyRunning",
  [ERROR_CODES.clvRefitInsufficientData]: "errors.clvRefitInsufficientData",
  [ERROR_CODES.clvRefitTooManyCustomers]: "errors.clvRefitTooManyCustomers",
  [ERROR_CODES.clvRefitNotFound]: "errors.clvRefitNotFound",
  [ERROR_CODES.clvRefitFailed]: "errors.clvRefitFailed",
  [ERROR_CODES.clvRefitStale]: "errors.clvRefitStale",
  [ERROR_CODES.clvRefitConvergenceFailed]: "errors.clvRefitConvergenceFailed",
} as const;

export type ClvRefitErrorKey =
  (typeof CLV_REFIT_ERROR_KEYS)[keyof typeof CLV_REFIT_ERROR_KEYS];

// A failed refit run can carry a scoring service code when the service call
// itself failed, so those map to refit wording instead of the scoring list
// wording.
export const CLV_REFIT_RUN_ERROR_KEYS = {
  [ERROR_CODES.scoringServiceUnavailable]: "errors.clvRefitServiceUnavailable",
  [ERROR_CODES.scoringServiceRejected]: "errors.clvRefitServiceRejected",
  [ERROR_CODES.scoringCancelled]: "errors.clvRefitCancelled",
} as const;

export type ClvRefitRunErrorKey =
  | ClvRefitErrorKey
  | (typeof CLV_REFIT_RUN_ERROR_KEYS)[keyof typeof CLV_REFIT_RUN_ERROR_KEYS];

function own<T extends object>(map: T, code: string): T[keyof T] | null {
  return Object.prototype.hasOwnProperty.call(map, code)
    ? map[code as keyof T]
    : null;
}

export function provenanceOf(code: string | null | undefined) {
  return code ? own(PROVENANCE_KEYS, code) : null;
}

export function learnerKeyOf(
  learner: string | null | undefined,
): LearnerKey | null {
  return learner ? own(LEARNER_KEYS, learner) : null;
}

export function mlStatusKey(status: string) {
  return own(ML_STATUS_KEYS, status);
}

export function scoringErrorKey(code: string | null | undefined) {
  return code ? own(SCORING_ERROR_KEYS, code) : null;
}

export function clvRefitErrorKey(
  code: string | null | undefined,
): ClvRefitErrorKey | null {
  return code ? own(CLV_REFIT_ERROR_KEYS, code) : null;
}

export function clvRefitRunErrorKey(
  code: string | null | undefined,
): ClvRefitRunErrorKey | null {
  if (!code) return null;
  return clvRefitErrorKey(code) ?? own(CLV_REFIT_RUN_ERROR_KEYS, code);
}

export function isScoringRunFinished(status: string | undefined): boolean {
  return status === "completed" || status === "failed";
}

// Poll while the run is not finished. Before the first answer there is no status
// yet, so keep polling; once finished, return false to stop.
export function scoringRunPollInterval(
  status: string | undefined,
): number | false {
  return isScoringRunFinished(status) ? false : LIMITS.scoringRunPollIntervalMs;
}

export type RunDisabledReason = "mlOff" | "noModel" | "running" | null;

// Why a Run scoring button is disabled, or null when it can run.
export function runDisabledReason(input: {
  mlStatus: string | undefined;
  hasActiveModel: boolean;
  running: boolean;
}): RunDisabledReason {
  if (input.running) return "running";
  if (input.mlStatus === "disabled") return "mlOff";
  if (!input.hasActiveModel) return "noModel";
  return null;
}

// The model a kind of score is produced with, as the registry shows it: the one
// marked in use, otherwise the newest trained. Null when none is synced.
export function newestModelOf(
  models: readonly ScoringModel[],
  kind: string,
): ScoringModel | null {
  const candidates = models.filter((model) => model.kind === kind);
  const inUse = candidates.find((model) => model.isActive);
  if (inUse) return inUse;
  return candidates.reduce<ScoringModel | null>(
    (newest, model) =>
      newest === null || model.trainedAt > newest.trainedAt ? model : newest,
    null,
  );
}

// The names a model's stored metrics use, mapped to their label in
// `insights.scoring.registry.metricNames`. Anything else is shown as stored.
export const REGISTRY_METRIC_NAMES = [
  "test",
  "tau_gain_top_share",
  "qini_coefficient",
  "auuc",
  "uplift_top_share",
  "auc_persuadable",
  "spearman_effect",
  "pearson_effect",
  "share_of_perfect_gain",
  "all_customers",
  "repeat_buyers",
  "single_order",
  "spearman_model",
  "spearman_rfm_score",
  "spearman_last_period_spend",
  "top_decile_capture_model",
  "top_decile_capture_rfm_score",
  "top_decile_capture_last_period_spend",
  "gini_model",
  "gini_rfm_score",
  "gini_last_period_spend",
  "total_purchase_error",
  "mae_purchases",
  "customers",
  "repeat_customers",
  "gg_customers",
  "population_mean_spend",
  "purchase_rate_per_day",
  "population_prior_clv",
  "frequency_monetary_pearson",
  "frequency_monetary_spearman",
  "bootstrap_replicates_succeeded",
] as const;

export type RegistryMetricName = (typeof REGISTRY_METRIC_NAMES)[number];

export function registryMetricNameOf(
  segment: string,
): RegistryMetricName | null {
  return (REGISTRY_METRIC_NAMES as readonly string[]).includes(segment)
    ? (segment as RegistryMetricName)
    : null;
}

export interface MetricLine {
  // "group", "name": the keys that lead to the number.
  path: string[];
  value: number;
}

function pointOf(node: unknown): number | null {
  if (typeof node !== "object" || node === null || !("point" in node)) {
    return null;
  }
  return typeof node.point === "number" ? node.point : null;
}

// Numeric metrics as flat lines at most two levels deep. A metric stored with
// its interval (`{ point, ci_low, ci_high }`) counts as its `point`. Text and
// deeper nesting are skipped, so the registry shows only figures it can format.
export function metricLines(metrics: unknown): MetricLine[] {
  const lines: MetricLine[] = [];
  function walk(node: unknown, path: string[], depth: number) {
    if (typeof node === "number") {
      lines.push({ path, value: node });
      return;
    }
    const point = pointOf(node);
    if (point !== null) {
      lines.push({ path, value: point });
      return;
    }
    if (depth >= 2 || typeof node !== "object" || node === null) return;
    for (const [key, child] of Object.entries(node)) {
      walk(child, [...path, key], depth + 1);
    }
  }
  walk(metrics, [], 0);
  return lines;
}
