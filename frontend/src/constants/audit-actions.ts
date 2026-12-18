export const AUDIT_ACTIONS = [
  "identity.member.role_changed",
  "identity.member.team_changed",
  "identity.member.deactivated",
  "identity.member.reactivated",
  "identity.invitation.created",
  "identity.invitation.accepted",
  "identity.invitation.revoked",
  "identity.team.created",
  "identity.team.renamed",
  "identity.team.deleted",
  "identity.organization.settings_changed",
  "identity.session.sign_in_failed",
  "identity.session.account_locked",
  "crm.contact.deleted",
  "crm.contact.restored",
  "crm.company.deleted",
  "crm.company.restored",
  "crm.contacts.exported",
  "crm.contacts.imported",
  "crm.orders.imported",
  "crm.order_webhook.secret_rotated",
  "crm.order_webhook.updated",
  "crm.order_webhook.deleted",
  "insights.ml_settings.changed",
  "insights.clv_refit.started",
  "campaigns.campaign.started",
  "campaigns.campaign.cancelled",
  "campaigns.campaign.paused",
  "campaigns.campaign.resumed",
  "campaigns.campaign.scheduled",
  "campaigns.campaign.deleted",
  "campaigns.campaign.copied",
] as const;

export type AuditActionCode = (typeof AUDIT_ACTIONS)[number];

export function auditActionMessageKey(code: string) {
  return code.replaceAll(".", "_");
}
