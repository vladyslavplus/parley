export const ROUTES = {
  home: "/",
  login: "/login",
  register: "/register",
  checkEmail: "/check-email",
  confirmEmail: "/confirm-email",
  forgotPassword: "/forgot-password",
  resetPassword: "/reset-password",
  acceptInvitation: "/accept-invitation",
  unsubscribe: "/unsubscribe",
  privacy: "/privacy",
  terms: "/terms",
  app: "/app",
  contacts: "/app/contacts",
  contactsImport: "/app/contacts/import",
  orders: "/app/orders",
  ordersImport: "/app/orders/import",
  companies: "/app/companies",
  deals: "/app/deals",
  tasks: "/app/tasks",
  campaigns: "/app/campaigns",
  campaignNew: "/app/campaigns/new",
  notifications: "/app/notifications",
  settingsProfile: "/app/settings/profile",
  settingsOrganization: "/app/settings/organization",
  settingsMembers: "/app/settings/members",
  settingsTeams: "/app/settings/teams",
  settingsPipeline: "/app/settings/pipeline",
  settingsAudit: "/app/settings/audit",
  settingsCustomFields: "/app/settings/custom-fields",
  settingsMl: "/app/settings/ml",
  settingsMlModels: "/app/settings/ml/models",
  settingsMlModelsCompare: "/app/settings/ml/models/compare",
  settingsNotifications: "/app/settings/notifications",
  devTokens: "/dev/tokens",
} as const;

export type Route = (typeof ROUTES)[keyof typeof ROUTES];

export const API_ROUTES = {
  register: "/api/auth/register",
  confirmEmail: "/api/auth/confirm-email",
  resendConfirmation: "/api/auth/resend-confirmation",
  login: "/api/auth/login",
  logout: "/api/auth/logout",
  forgotPassword: "/api/auth/forgot-password",
  resetPassword: "/api/auth/reset-password",
  switchOrganization: "/api/auth/switch-organization",
  acceptInvitation: "/api/auth/accept-invitation",
  unsubscribe: "/api/unsubscribe",
  backend: "/api/backend",
} as const;

// OpenAPI paths of the backend endpoints the browser calls through the BFF
// proxy. Path parameters are passed as values, see `backendJson`.
export const BACKEND_PATHS = {
  activities: "/activities",
  auditEvents: "/audit-events",
  campaignById: "/campaigns/{id}",
  campaignCancel: "/campaigns/{id}/cancel",
  campaignCopy: "/campaigns/{id}/copy",
  campaignPause: "/campaigns/{id}/pause",
  campaignPrepare: "/campaigns/{id}/prepare",
  campaignResume: "/campaigns/{id}/resume",
  campaignSchedule: "/campaigns/{id}/schedule",
  campaignProgress: "/campaigns/{id}/progress",
  campaignRecipients: "/campaigns/{id}/recipients",
  campaignResultCharts: "/campaigns/{id}/results/charts",
  campaignResults: "/campaigns/{id}/results",
  campaignResultsRefresh: "/campaigns/{id}/results/refresh",
  campaignReview: "/campaigns/{id}/review",
  campaigns: "/campaigns",
  campaignStart: "/campaigns/{id}/start",
  campaignTestSend: "/campaigns/{id}/test-send",
  companies: "/companies",
  companiesBulkDelete: "/companies/bulk-delete",
  companiesBulkOwner: "/companies/bulk-owner",
  companyById: "/companies/{id}",
  companyRestore: "/companies/{id}/restore",
  contactById: "/contacts/{id}",
  contactExportById: "/contacts/exports/{id}",
  contactExports: "/contacts/exports",
  contactImportById: "/contacts/imports/{id}",
  contactImportErrors: "/contacts/imports/{id}/errors",
  contactImportPreview: "/contacts/imports/preview",
  contactImports: "/contacts/imports",
  contactRestore: "/contacts/{id}/restore",
  contacts: "/contacts",
  contactsBulkDelete: "/contacts/bulk-delete",
  contactsBulkOwner: "/contacts/bulk-owner",
  contactsBulkTags: "/contacts/bulk-tags",
  contactsBulkTagsRemove: "/contacts/bulk-tags/remove",
  contactScores: "/contacts/{contactId}/scores",
  contactTag: "/contacts/{id}/tags/{tagId}",
  contactTags: "/contacts/{id}/tags",
  customFieldArchive: "/custom-fields/{id}/archive",
  customFieldById: "/custom-fields/{id}",
  customFields: "/custom-fields",
  dashboardsOverview: "/dashboards/overview",
  dealById: "/deals/{id}",
  dealMove: "/deals/{id}/move",
  dealRestore: "/deals/{id}/restore",
  deals: "/deals",
  deliveryWebhook: "/campaigns/delivery-webhook",
  deliveryWebhookRotate: "/campaigns/delivery-webhook/rotate",
  insightsClvRefitReadiness: "/insights/clv-refit/readiness",
  insightsClvRefitRun: "/insights/clv-refit-runs/{runId}",
  insightsClvRefitRuns: "/insights/clv-refit-runs",
  insightsMlSettings: "/insights/ml-settings",
  insightsModelEvaluation: "/insights/models/{version}/evaluation",
  insightsModels: "/insights/models",
  insightsScoringRun: "/insights/scoring-runs/{scoringRunId}",
  insightsScoringStatus: "/insights/scoring-status",
  insightsModelsSync: "/insights/models/sync",
  insightsPriority: "/insights/priority",
  insightsPrioritySegments: "/insights/priority/segments",
  insightsScoringRuns: "/insights/scoring-runs",
  invitationRevoke: "/invitations/{id}/revoke",
  invitations: "/invitations",
  me: "/me",
  memberDeactivate: "/members/{id}/deactivate",
  memberRole: "/members/{id}/role",
  members: "/members",
  memberTeam: "/members/{id}/team",
  meProfile: "/me/profile",
  myOrganizations: "/me/organizations",
  noteById: "/notes/{id}",
  notes: "/notes",
  notificationRead: "/notifications/{id}/read",
  notifications: "/notifications",
  notificationsPreferences: "/notifications/preferences",
  notificationsReadAll: "/notifications/read-all",
  notificationsUnreadCount: "/notifications/unread-count",
  orderCancel: "/orders/{id}/cancel",
  orderImportById: "/orders/imports/{id}",
  orderImportErrors: "/orders/imports/{id}/errors",
  orderImportPreview: "/orders/imports/preview",
  orderImports: "/orders/imports",
  orderWebhook: "/orders/webhook",
  orderWebhookRotate: "/orders/webhook/rotate",
  orders: "/orders",
  ordersSummary: "/orders/summary",
  organizationById: "/organizations/{id}",
  owners: "/owners",
  pipelineBoard: "/pipelines/{id}/board",
  pipelineById: "/pipelines/{id}",
  pipelines: "/pipelines",
  pipelineStageById: "/pipelines/{id}/stages/{stageId}",
  pipelineStages: "/pipelines/{id}/stages",
  pipelineStagesOrder: "/pipelines/{id}/stages/order",
  savedViewById: "/saved-views/{id}",
  savedViews: "/saved-views",
  search: "/search",
  segmentById: "/segments/{id}",
  segmentMembers: "/segments/{id}/members",
  segments: "/segments",
  segmentsPreview: "/segments/preview",
  suppressionById: "/suppressions/{id}",
  suppressions: "/suppressions",
  tags: "/tags",
  taskById: "/tasks/{id}",
  taskComplete: "/tasks/{id}/complete",
  taskReopen: "/tasks/{id}/reopen",
  tasks: "/tasks",
  tasksMine: "/tasks/mine",
  tasksMineOverdueCount: "/tasks/mine/overdue-count",
  tasksOverdueCount: "/tasks/overdue-count",
  teamById: "/teams/{id}",
  teams: "/teams",
  telegramLink: "/telegram/link",
  telegramLinkCode: "/telegram/link-code",
  telegramStatus: "/telegram/status",
  templateById: "/templates/{id}",
  templatePreview: "/templates/{id}/preview",
  templates: "/templates",
} as const;

export const ROUTE_PARAMS = {
  returnUrl: "returnUrl",
  email: "email",
  compareVersions: "versions",
  userId: "userId",
  token: "token",
} as const;

export const APP_AREA_SEGMENT = "app";

export function contactRecordRoute(id: string): string {
  return `${ROUTES.contacts}/${id}`;
}

// The evaluation page of one model version.
export function modelEvaluationRoute(version: string): string {
  return `${ROUTES.settingsMlModels}/${encodeURIComponent(version)}`;
}

// The comparison page with the chosen versions already in its query.
export function modelCompareRoute(versions: readonly string[]): string {
  const list = versions.map(encodeURIComponent).join(",");
  return `${ROUTES.settingsMlModelsCompare}?${ROUTE_PARAMS.compareVersions}=${list}`;
}

export function campaignRoute(id: string): string {
  return `${ROUTES.campaigns}/${id}`;
}

// The tasks page opens on "My tasks"; a caller whose tasks scope is wider than
// their own sees the matching overdue list under "All tasks".
export function tasksOverdueRoute(allTasks: boolean): string {
  return `${ROUTES.tasks}?${allTasks ? "tab=all&" : ""}status=overdue`;
}

export function companyRecordRoute(id: string): string {
  return `${ROUTES.companies}/${id}`;
}

export function dealRecordRoute(id: string): string {
  return `${ROUTES.deals}/${id}`;
}

export function contactExportDownloadRoute(id: string): string {
  return `${API_ROUTES.backend}/contacts/exports/${encodeURIComponent(id)}/download`;
}

export function contactImportErrorsRoute(id: string): string {
  return `${API_ROUTES.backend}/contacts/imports/${encodeURIComponent(id)}/errors`;
}

export function orderImportErrorsRoute(id: string): string {
  return `${API_ROUTES.backend}/orders/imports/${encodeURIComponent(id)}/errors`;
}
