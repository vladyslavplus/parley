import type { Schemas } from "@/lib/api/schemas";

// Insights and dashboard contracts, generated from the OpenAPI document.
export type PriorityItem = Schemas["PriorityItemView"];
export type PriorityPage = Schemas["PriorityListPageView"];
export type PrioritySegmentCounts = Schemas["PrioritySegmentCountsView"];
export type PrioritySegmentCount = Schemas["PrioritySegmentCountView"];
export type MlSettings = Schemas["MlSettingsView"];
export type MlSettingsRequest = Schemas["MlSettingsRequest"];
export type PipelineStage = Schemas["DashboardPipelineStageView"];
export type LatestCampaign = Schemas["LatestCampaignView"];
export type DashboardOverview = Schemas["DashboardOverviewView"];
export type ScoringRun = Schemas["ScoringRunView"];
export type ScoringModel = Schemas["ScoringModelView"];
export type ScoringStatus = Schemas["ScoringStatusView"];
export type ScoringKindStatus = Schemas["ScoringKindStatusView"];
export type ScoringFreshness = ScoringKindStatus["freshness"];
export type ContactScores = Schemas["ContactScoresView"];
export type ContactScore = Schemas["ContactScoreItemView"];
export type ClvRefitReadinessView = Schemas["ClvRefitReadinessView"];
export type ClvRefitRunView = Schemas["ClvRefitRunView"];
export type ModelEvaluation = Schemas["ModelEvaluationView"];
