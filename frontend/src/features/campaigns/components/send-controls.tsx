"use client";

import { CalendarClock, Mail, Send } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { useId, useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { Input } from "@/components/ui/input";
import { ERROR_CODES } from "@/constants/error-codes";
import { PERMISSIONS } from "@/constants/permissions";
import { useCampaignReview } from "@/features/campaigns/hooks/use-campaign-api";
import { useCampaignSending } from "@/features/campaigns/hooks/use-campaign-delivery";
import { useCampaignLifecycle } from "@/features/campaigns/hooks/use-campaign-lifecycle";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { CAMPAIGN_STATUSES, toNumber } from "@/features/campaigns/types";
import { useCan } from "@/features/session/components/can";
import { StartSendingHint } from "@/features/campaigns/components/campaign-hints";
import { useMe } from "@/lib/api/hooks/use-api";
import { toApiError } from "@/lib/errors";
import { formatDateTime } from "@/lib/formatters";
import {
  displayTimeZone,
  localDateTimeStringToUtcIso,
  utcIsoToLocalDateTimeString,
} from "@/lib/time-zones";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";

function ScheduleControl({
  campaignId,
  scheduledAt,
  timeZone,
}: {
  campaignId: string;
  scheduledAt: string | null;
  timeZone: string;
}) {
  const t = useTranslations("campaigns.schedule");
  const locale = useLocale();
  const errorText = useErrorText();
  const lifecycle = useCampaignLifecycle();
  const inputId = useId();
  const [value, setValue] = useState(() =>
    utcIsoToLocalDateTimeString(scheduledAt, timeZone),
  );
  const [pending, setPending] = useState<"save" | "clear" | null>(null);
  const [error, setError] = useState<unknown>(null);

  async function saveSchedule() {
    const utc = localDateTimeStringToUtcIso(value, timeZone);
    if (!utc) return;
    setPending("save");
    setError(null);
    try {
      await lifecycle.schedule(campaignId, utc);
      showSuccessToast(t(scheduledAt ? "updatedToast" : "scheduledToast"));
    } catch (err) {
      setError(err);
    } finally {
      setPending(null);
    }
  }

  async function clearSchedule() {
    setPending("clear");
    setError(null);
    try {
      await lifecycle.schedule(campaignId, null);
      showSuccessToast(t("clearedToast"));
    } catch (err) {
      setError(err);
    } finally {
      setPending(null);
    }
  }

  return (
    <div className="space-y-2">
      {scheduledAt ? (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-[var(--radius-card)] border border-info/40 bg-info/10 px-3 py-2 text-xs text-foreground">
          <span className="flex items-center gap-1.5">
            <CalendarClock className="h-3.5 w-3.5 shrink-0 text-info" />
            <span>
              {t("scheduledFor", {
                date: formatDateTime(scheduledAt, locale, timeZone),
              })}
            </span>
          </span>
          <Button
            type="button"
            variant="secondary"
            className="px-3 text-xs"
            disabled={pending !== null}
            onClick={() => void clearSchedule()}
          >
            {pending === "clear" ? t("clearing") : t("clear")}
          </Button>
        </div>
      ) : null}
      <div className="space-y-1.5">
        <label
          htmlFor={inputId}
          className="block text-xs font-medium text-foreground"
        >
          {t("label", { timeZone })}
        </label>
        <div className="flex flex-wrap items-center gap-2">
          <Input
            id={inputId}
            type="datetime-local"
            value={value}
            disabled={pending !== null}
            onChange={(event) => setValue(event.target.value)}
            className="w-auto"
          />
          <Button
            type="button"
            variant="secondary"
            className="gap-1.5 px-3 text-xs"
            disabled={!value || pending !== null}
            onClick={() => void saveSchedule()}
          >
            <CalendarClock className="h-3.5 w-3.5" />
            <span>
              {pending === "save"
                ? t("scheduling")
                : scheduledAt
                  ? t("update")
                  : t("schedule")}
            </span>
          </Button>
        </div>
        <p className="text-xs text-muted-foreground">
          {t("hint", { timeZone })}
        </p>
      </div>
      {error ? <Alert tone="error">{errorText(error)}</Alert> : null}
    </div>
  );
}

// "Start sending", the test email and the send schedule of a ready campaign.
// All of them need `campaigns.send`; the server decides, this only hides what
// cannot work.
export function SendControls({
  campaignId,
  status,
  scheduledAt,
}: {
  campaignId: string;
  status: string;
  scheduledAt: string | null;
}) {
  const t = useTranslations("campaigns.send");
  const errorText = useErrorText();
  const canSend = useCan(PERMISSIONS.campaignsSend);
  const sending = useCampaignSending(campaignId);
  const review = useCampaignReview(campaignId, status === "ready", false);
  const { data: me } = useMe();
  const timeZone = displayTimeZone(me);
  const [attempt] = useState(() => new AttemptKey());
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [testPending, setTestPending] = useState(false);

  if (!canSend || status !== CAMPAIGN_STATUSES.ready) return null;

  const recipients = review.data
    ? toNumber(review.data.treatment.targetedCount)
    : null;

  async function sendTest() {
    setTestPending(true);
    try {
      await sending.sendTest();
      showSuccessToast(t("testSent"));
    } catch (error) {
      showErrorToast(
        toApiError(error).code === ERROR_CODES.testSendRateLimited
          ? t("testRateLimited")
          : errorText(error),
      );
    } finally {
      setTestPending(false);
    }
  }

  async function confirmStart() {
    // A failed try keeps its key, so confirming again is a retry of the same
    // attempt; success or closing the dialog ends the attempt.
    await sending.start(attempt.next());
    attempt.finish();
    showSuccessToast(t("started"));
  }

  return (
    <>
      <div className="flex flex-wrap items-center gap-2">
        <Button
          type="button"
          variant="primary"
          className="gap-1.5 px-3 text-xs"
          onClick={() => setConfirmOpen(true)}
        >
          <Send className="h-4 w-4" />
          <span>{t("start")}</span>
        </Button>
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          disabled={testPending}
          onClick={() => void sendTest()}
        >
          <Mail className="h-4 w-4" />
          <span>{testPending ? t("testSending") : t("test")}</span>
        </Button>
        <StartSendingHint />
      </div>
      <p className="text-xs text-muted-foreground">{t("testHint")}</p>

      <div className="max-w-xl rounded-[var(--radius-card)] border border-border bg-card/40 p-4">
        <ScheduleControl
          key={`${scheduledAt ?? "none"}:${timeZone}`}
          campaignId={campaignId}
          scheduledAt={scheduledAt}
          timeZone={timeZone}
        />
      </div>

      <ConfirmDialog
        open={confirmOpen}
        onOpenChange={(open) => {
          if (!open) attempt.finish();
          setConfirmOpen(open);
        }}
        destructive={false}
        title={t("confirm.title")}
        description={
          recipients === null
            ? t("confirm.descriptionUnknown")
            : t("confirm.description", { count: recipients })
        }
        confirmLabel={t("confirm.action")}
        onConfirm={confirmStart}
      />
    </>
  );
}
