"use client";

import { ArrowLeft, CalendarClock, SearchX } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";

import { LoadingBlock } from "@/components/layout/loading-block";
import { Alert } from "@/components/ui/alert";
import { buttonVariants } from "@/components/ui/button";
import { EmptyState } from "@/components/ui/empty-state";
import { ERROR_CODES } from "@/constants/error-codes";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";
import { CampaignReadOnlyActions } from "@/features/campaigns/components/campaign-actions";
import { SendControls } from "@/features/campaigns/components/send-controls";
import { ProgressPanel } from "@/features/campaigns/progress/progress-panel";
import { hasDelivery } from "@/features/campaigns/progress/progress-state";
import { RecipientsPanel } from "@/features/campaigns/recipients/recipients-panel";
import { ResultsPanel } from "@/features/campaigns/results/results-panel";
import { ReviewStep } from "@/features/campaigns/components/builder/review-step";
import { CampaignBuilder } from "@/features/campaigns/components/campaign-builder";
import { StatusHint } from "@/features/campaigns/components/campaign-hints";
import { CampaignStatusBadge } from "@/features/campaigns/components/campaign-status-badge";
import { CampaignTargetingModel } from "@/features/campaigns/components/targeting-model";
import { useCampaign } from "@/features/campaigns/hooks/use-campaign-api";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import {
  useSegment,
  useTemplate,
} from "@/features/campaigns/hooks/use-library";
import { draftFromCampaign } from "@/features/campaigns/lib/campaign-draft";
import {
  CAMPAIGN_SOURCES,
  CAMPAIGN_STATUSES,
  type Campaign,
} from "@/features/campaigns/types";
import { useCan } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { useMe } from "@/lib/api/hooks/use-api";
import { toApiError } from "@/lib/errors";
import { formatDateTime } from "@/lib/formatters";
import { displayTimeZone } from "@/lib/time-zones";

function BackLink() {
  const t = useTranslations("campaigns.builder");
  return (
    <Link
      href={ROUTES.campaigns}
      className={buttonVariants({
        variant: "secondary",
        className: "gap-1.5 px-3 text-xs",
      })}
    >
      <ArrowLeft className="h-4 w-4" />
      <span>{t("backToList")}</span>
    </Link>
  );
}

// A campaign that can no longer be edited: its settings, counts and review.
function CampaignReadOnly({ campaign }: { campaign: Campaign }) {
  const t = useTranslations("campaigns.detail");
  const tSchedule = useTranslations("campaigns.schedule");
  const locale = useLocale();
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const template = useTemplate(campaign.templateId);
  const segment = useSegment(campaign.segmentId);
  const draft = draftFromCampaign(campaign);
  const canManage = useCan(PERMISSIONS.campaignsManage);
  const canRead = useCan(PERMISSIONS.campaignsRead);
  // Seeded from the historic dataset in every status: no email was sent.
  const isDemo = campaign.source === CAMPAIGN_SOURCES.demoSeed;
  const scheduled =
    campaign.status === CAMPAIGN_STATUSES.ready && campaign.scheduledAt;
  // The ranking model is pinned with the audience; it is null for a campaign
  // that does not target by score.
  const targetingSnapshot =
    campaign.targetingModelName && campaign.targetingModelVersion
      ? {
          name: campaign.targetingModelName,
          version: campaign.targetingModelVersion,
          provenance: campaign.targetingProvenance,
        }
      : null;

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="truncate text-xl font-bold tracking-tight text-foreground">
              {campaign.name}
            </h1>
            <CampaignStatusBadge status={campaign.status} />
            <StatusHint />
            {isDemo ? (
              <span className="inline-flex h-5 items-center rounded-full bg-muted px-2 text-[11px] font-medium text-foreground">
                {t("demoBadge")}
              </span>
            ) : null}
            {scheduled ? (
              <span className="inline-flex items-center gap-1 rounded-full bg-info/10 px-2 py-0.5 text-[11px] font-medium text-info">
                <CalendarClock
                  className="h-3 w-3 shrink-0"
                  aria-hidden="true"
                />
                <span>
                  {tSchedule("scheduledFor", {
                    date: formatDateTime(scheduled, locale, timeZone),
                  })}
                </span>
              </span>
            ) : null}
          </div>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t("readOnly")}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <CampaignReadOnlyActions
            campaignId={campaign.id}
            campaignName={campaign.name}
            status={campaign.status}
          />
          <BackLink />
        </div>
      </div>

      <dl className="grid max-w-2xl grid-cols-1 gap-4 rounded-[var(--radius-card)] border border-border bg-card/40 p-4 sm:grid-cols-2">
        <div>
          <dt className="text-xs text-muted-foreground">{t("template")}</dt>
          <dd className="min-h-6 text-sm font-medium text-foreground">
            {template.data?.name ?? "…"}
          </dd>
        </div>
        <div>
          <dt className="text-xs text-muted-foreground">{t("audience")}</dt>
          <dd className="min-h-6 text-sm font-medium text-foreground">
            {campaign.segmentId ? (segment.data?.name ?? "…") : t("everyone")}
          </dd>
        </div>
      </dl>

      <SendControls
        campaignId={campaign.id}
        status={campaign.status}
        scheduledAt={campaign.scheduledAt}
      />

      {hasDelivery(campaign.status) ? (
        <>
          {campaign.status === CAMPAIGN_STATUSES.completed ? null : (
            <CampaignTargetingModel snapshot={targetingSnapshot} />
          )}
          <ProgressPanel
            campaignId={campaign.id}
            status={campaign.status}
            pausedAt={campaign.pausedAt}
          />
        </>
      ) : (
        <ReviewStep
          draft={draft}
          campaignId={campaign.id}
          flush={() => Promise.resolve(true)}
          canAct={canManage}
          onEditTargeting={() => undefined}
          snapshot={targetingSnapshot}
        />
      )}

      {campaign.status === CAMPAIGN_STATUSES.completed ? (
        <ResultsPanel
          campaignId={campaign.id}
          enabled
          snapshot={targetingSnapshot}
        />
      ) : null}

      {canRead && campaign.audienceFrozenAt ? (
        <RecipientsPanel campaignId={campaign.id} isDemo={isDemo} />
      ) : null}
    </div>
  );
}

export function CampaignDetail({ id }: { id: string }) {
  const t = useTranslations("campaigns.detail");
  const errorText = useErrorText();
  const canManage = useCan(PERMISSIONS.campaignsManage);
  const query = useCampaign(id);

  if (query.isPending) return <LoadingBlock />;

  if (query.isError) {
    const notFound =
      toApiError(query.error).code === ERROR_CODES.campaignNotFound;
    if (!notFound) {
      return (
        <div className="space-y-3">
          <Alert tone="error">{errorText(query.error)}</Alert>
          <BackLink />
        </div>
      );
    }
    return (
      <EmptyState
        icon={SearchX}
        title={t("notFound.title")}
        description={t("notFound.description")}
        action={<BackLink />}
      />
    );
  }

  const campaign = query.data;
  if (campaign.status === CAMPAIGN_STATUSES.draft && canManage) {
    return <CampaignBuilder key={campaign.id} initial={campaign} />;
  }
  return <CampaignReadOnly campaign={campaign} />;
}
