"use client";

import { Ban, Copy, Loader2, Pause, Play, Trash2 } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";

import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES, campaignRoute } from "@/constants/routes";
import { useCampaignLifecycle } from "@/features/campaigns/hooks/use-campaign-lifecycle";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { CAMPAIGN_STATUSES } from "@/features/campaigns/types";
import { useCan } from "@/features/session/components/can";
import { useRouter } from "@/i18n/navigation";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

type ReadOnlyAction = "cancel" | "pause" | "resume";

const READ_ONLY_CONFIRMS = {
  cancel: {
    title: "confirm.cancel.title",
    description: "confirm.cancel.description",
    label: "cancel",
    toast: "cancelledToast",
  },
  pause: {
    title: "confirm.pause.title",
    description: "confirm.pause.description",
    label: "pause",
    toast: "pausedToast",
  },
  resume: {
    title: "confirm.resume.title",
    description: "confirm.resume.description",
    label: "resume",
    toast: "resumedToast",
  },
} as const;

type DraftAction = "cancel" | "delete";

const DRAFT_CONFIRMS = {
  cancel: {
    title: "confirm.cancel.title",
    description: "confirm.cancel.description",
    label: "cancel",
    toast: "cancelledToast",
  },
  delete: {
    title: "confirm.deleteDraft.title",
    description: "confirm.deleteDraft.description",
    label: "deleteDraft",
    toast: "draftDeletedToast",
  },
} as const;

// Header actions of a campaign that can no longer be edited. The server
// decides access on every call; the permissions only hide what cannot work.
export function CampaignReadOnlyActions({
  campaignId,
  campaignName,
  status,
}: {
  campaignId: string;
  campaignName: string;
  status: string;
}) {
  const t = useTranslations("campaigns.actions");
  const errorText = useErrorText();
  const canManage = useCan(PERMISSIONS.campaignsManage);
  const canSend = useCan(PERMISSIONS.campaignsSend);
  const lifecycle = useCampaignLifecycle();
  const router = useRouter();
  const [attempt] = useState(() => new AttemptKey());
  const [confirm, setConfirm] = useState<ReadOnlyAction | null>(null);
  const [copying, setCopying] = useState(false);

  const showCopy = canManage;
  const showCancel = canManage && status === CAMPAIGN_STATUSES.ready;
  const showPause = canSend && status === CAMPAIGN_STATUSES.sending;
  const showResume = canSend && status === CAMPAIGN_STATUSES.paused;
  const config = confirm ? READ_ONLY_CONFIRMS[confirm] : null;

  async function copyCampaign() {
    setCopying(true);
    try {
      const copied = await lifecycle.copy(
        campaignId,
        attempt.next(`copy:${campaignId}`),
      );
      attempt.finish();
      showSuccessToast(t("copyToast"));
      router.push(campaignRoute(copied.id));
    } catch (error) {
      showErrorToast(errorText(error));
    } finally {
      setCopying(false);
    }
  }

  async function runConfirmed() {
    if (!confirm) return;
    const key = attempt.next(confirm);
    if (confirm === "cancel") await lifecycle.cancel(campaignId, key);
    else if (confirm === "pause") await lifecycle.pause(campaignId, key);
    else await lifecycle.resume(campaignId, key);
    showSuccessToast(t(READ_ONLY_CONFIRMS[confirm].toast));
  }

  if (!showCopy && !showCancel && !showPause && !showResume) return null;

  return (
    <>
      <div className="flex flex-wrap items-center gap-2">
        {showCopy ? (
          <Button
            type="button"
            variant="secondary"
            className="gap-1.5 px-3 text-xs"
            disabled={copying}
            onClick={() => void copyCampaign()}
          >
            {copying ? (
              <Loader2 className="h-3.5 w-3.5 animate-spin motion-reduce:animate-none" />
            ) : (
              <Copy className="h-3.5 w-3.5" />
            )}
            <span>{t("copy")}</span>
          </Button>
        ) : null}
        {showCancel ? (
          <Button
            type="button"
            variant="secondary"
            className="gap-1.5 px-3 text-xs"
            onClick={() => setConfirm("cancel")}
          >
            <Ban className="h-3.5 w-3.5" />
            <span>{t("cancel")}</span>
          </Button>
        ) : null}
        {showPause ? (
          <Button
            type="button"
            variant="secondary"
            className="gap-1.5 px-3 text-xs"
            onClick={() => setConfirm("pause")}
          >
            <Pause className="h-3.5 w-3.5" />
            <span>{t("pause")}</span>
          </Button>
        ) : null}
        {showResume ? (
          <Button
            type="button"
            variant="primary"
            className="gap-1.5 px-3 text-xs"
            onClick={() => setConfirm("resume")}
          >
            <Play className="h-3.5 w-3.5" />
            <span>{t("resume")}</span>
          </Button>
        ) : null}
      </div>
      <ConfirmDialog
        open={confirm !== null}
        onOpenChange={(open) => {
          if (!open) {
            setConfirm(null);
            attempt.finish();
          }
        }}
        destructive={confirm === "cancel"}
        title={config ? t(config.title) : ""}
        description={
          config ? t(config.description, { name: campaignName }) : ""
        }
        confirmLabel={config ? t(config.label) : undefined}
        onConfirm={runConfirmed}
      />
    </>
  );
}

// Header actions of a saved draft in the builder: copy it, cancel it or delete
// it. Pending edits are flushed first so the action sees the stored draft.
export function CampaignDraftActions({
  campaignId,
  campaignName,
  flush,
  onSettled,
}: {
  campaignId: string;
  campaignName: string;
  flush: () => Promise<void>;
  onSettled: () => void;
}) {
  const t = useTranslations("campaigns.actions");
  const errorText = useErrorText();
  const lifecycle = useCampaignLifecycle();
  const router = useRouter();
  const [attempt] = useState(() => new AttemptKey());
  const [confirm, setConfirm] = useState<DraftAction | null>(null);
  const [copying, setCopying] = useState(false);
  const config = confirm ? DRAFT_CONFIRMS[confirm] : null;

  async function copyDraft() {
    setCopying(true);
    try {
      await flush();
      const copied = await lifecycle.copy(
        campaignId,
        attempt.next(`copy:${campaignId}`),
      );
      attempt.finish();
      onSettled();
      showSuccessToast(t("copyToast"));
      router.push(campaignRoute(copied.id));
    } catch (error) {
      showErrorToast(errorText(error));
    } finally {
      setCopying(false);
    }
  }

  async function runConfirmed() {
    if (!confirm) return;
    await flush();
    if (confirm === "cancel") {
      await lifecycle.cancel(campaignId, attempt.next("cancel"));
      onSettled();
      showSuccessToast(t("cancelledToast"));
    } else {
      await lifecycle.deleteDraft(campaignId);
      onSettled();
      showSuccessToast(t("draftDeletedToast"));
      router.push(ROUTES.campaigns);
    }
  }

  return (
    <>
      <div className="flex flex-wrap items-center gap-2">
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          disabled={copying}
          onClick={() => void copyDraft()}
        >
          {copying ? (
            <Loader2 className="h-3.5 w-3.5 animate-spin motion-reduce:animate-none" />
          ) : (
            <Copy className="h-3.5 w-3.5" />
          )}
          <span>{t("copy")}</span>
        </Button>
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          onClick={() => setConfirm("cancel")}
        >
          <Ban className="h-3.5 w-3.5" />
          <span>{t("cancel")}</span>
        </Button>
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          onClick={() => setConfirm("delete")}
        >
          <Trash2 className="h-3.5 w-3.5" />
          <span>{t("deleteDraft")}</span>
        </Button>
      </div>
      <ConfirmDialog
        open={confirm !== null}
        onOpenChange={(open) => {
          if (!open) {
            setConfirm(null);
            attempt.finish();
          }
        }}
        destructive
        title={config ? t(config.title) : ""}
        description={
          config ? t(config.description, { name: campaignName }) : ""
        }
        confirmLabel={config ? t(config.label) : undefined}
        onConfirm={runConfirmed}
      />
    </>
  );
}
