"use client";

import { useLocale, useTranslations } from "next-intl";
import { Copy } from "lucide-react";
import { useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import {
  useDeleteDeliveryWebhook,
  useDeliveryWebhook,
  useRotateDeliveryWebhook,
  useUpdateDeliveryWebhook,
} from "@/features/campaigns/hooks/use-delivery-webhook";
import { formatDateTime, formatNumber } from "@/lib/formatters";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";
import { cn } from "@/lib/utils";

const SIGNING_FORMULA = 'v1=HEX(HMAC_SHA256(secret, "{timestamp}.{rawBody}"))';
const PAYLOAD_EXAMPLE = `{
  "eventId": "evt_1042",
  "eventType": "hard_bounce",
  "email": "ada@example.com",
  "occurredAt": "2026-12-15T09:30:00Z"
}`;

// Settings of the inbound delivery webhook: one endpoint per organization,
// signed with a secret that is shown once when it is generated or rotated.
export function DeliveryWebhookCard() {
  const t = useTranslations("campaigns.deliveryWebhook");
  const locale = useLocale();
  const errorText = useErrorText();
  const query = useDeliveryWebhook(true);
  const rotate = useRotateDeliveryWebhook();
  const update = useUpdateDeliveryWebhook();
  const remove = useDeleteDeliveryWebhook();
  const [revealedSecret, setRevealedSecret] = useState<string | null>(null);
  const [rotateOpen, setRotateOpen] = useState(false);
  const [removeOpen, setRemoveOpen] = useState(false);

  async function copyText(text: string, successMessage: string) {
    try {
      await navigator.clipboard.writeText(text);
      showSuccessToast(successMessage);
    } catch {
      showErrorToast(t("copyFailed"));
    }
  }

  async function generateSecret() {
    try {
      const result = await rotate.mutateAsync();
      setRevealedSecret(result.secret);
      showSuccessToast(t("generated"));
    } catch (error) {
      showErrorToast(errorText(error));
    }
  }

  async function confirmRotate() {
    const result = await rotate.mutateAsync();
    setRevealedSecret(result.secret);
    showSuccessToast(t("rotated"));
  }

  async function confirmRemove() {
    await remove.mutateAsync();
    setRevealedSecret(null);
    showSuccessToast(t("removed"));
  }

  function toggleEnabled() {
    if (!query.data) return;
    const nextEnabled = !query.data.enabled;
    update.mutate(
      { enabled: nextEnabled },
      {
        onSuccess: (updated) =>
          showSuccessToast(
            updated.enabled ? t("enabledSaved") : t("disabledSaved"),
          ),
        onError: (error) => showErrorToast(errorText(error)),
      },
    );
  }

  const header = (
    <div>
      <h2
        id="delivery-webhook-card-title"
        className="text-sm font-semibold text-foreground"
      >
        {t("title")}
      </h2>
      <p className="mt-0.5 text-xs text-muted-foreground">{t("subtitle")}</p>
    </div>
  );

  if (query.isPending && !query.data) {
    return (
      <section
        aria-labelledby="delivery-webhook-card-title"
        className="max-w-2xl space-y-4 rounded-[var(--radius-card)] border border-border bg-card p-4"
      >
        {header}
        <div className="space-y-3" aria-hidden="true">
          <Skeleton className="h-5 w-48" />
          <Skeleton className="h-8 w-full" />
          <Skeleton className="h-16 w-full" />
        </div>
        <span className="sr-only">{t("skeletonLabel")}</span>
      </section>
    );
  }

  if (query.isError && !query.data) {
    return (
      <section
        aria-labelledby="delivery-webhook-card-title"
        className="max-w-2xl space-y-4 rounded-[var(--radius-card)] border border-border bg-card p-4"
      >
        {header}
        <Alert tone="error">{errorText(query.error)}</Alert>
      </section>
    );
  }

  const config = query.data;
  if (!config) return null;

  return (
    <section
      aria-labelledby="delivery-webhook-card-title"
      className="max-w-2xl space-y-4 rounded-[var(--radius-card)] border border-border bg-card p-4"
    >
      {header}

      {revealedSecret ? (
        <Alert tone="warning">
          <div className="space-y-2">
            <p className="text-xs font-semibold">{t("oneTimeTitle")}</p>
            <p className="text-xs">{t("oneTimeBody")}</p>
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-xs">{t("signingSecretLabel")}</span>
              <code className="break-all rounded-[var(--radius-control)] border border-border bg-background px-2 py-1 font-mono text-xs text-foreground">
                {revealedSecret}
              </code>
              <Button
                type="button"
                variant="secondary"
                className="gap-1 px-2 text-xs"
                onClick={() => void copyText(revealedSecret, t("secretCopied"))}
              >
                <Copy className="h-3.5 w-3.5" aria-hidden="true" />
                {t("copySecret")}
              </Button>
              <Button
                type="button"
                variant="secondary"
                className="px-2 text-xs"
                onClick={() => setRevealedSecret(null)}
              >
                {t("dismiss")}
              </Button>
            </div>
          </div>
        </Alert>
      ) : null}

      {!config.configured ? (
        <div className="space-y-3">
          <p className="text-xs text-muted-foreground">{t("description")}</p>
          <Button
            type="button"
            className="px-3 text-xs"
            onClick={() => void generateSecret()}
            disabled={rotate.isPending}
          >
            {rotate.isPending ? t("generating") : t("generate")}
          </Button>
        </div>
      ) : (
        <div className="space-y-4">
          <div className="flex items-center justify-between gap-4">
            <span
              id="delivery-webhook-enabled-label"
              className="text-sm font-medium text-foreground"
            >
              {t("enabledLabel")}
            </span>
            <div className="flex items-center gap-3">
              <span className="text-xs tabular-nums text-muted-foreground">
                {config.enabled ? t("enabled") : t("disabled")}
              </span>
              <button
                type="button"
                role="switch"
                aria-checked={config.enabled}
                aria-labelledby="delivery-webhook-enabled-label"
                onClick={toggleEnabled}
                disabled={update.isPending}
                className={cn(
                  "relative inline-flex h-6 w-11 shrink-0 cursor-pointer items-center rounded-full border border-input transition-colors motion-reduce:transition-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-50",
                  config.enabled ? "bg-primary" : "bg-muted",
                )}
              >
                <span
                  aria-hidden="true"
                  className={cn(
                    "inline-block h-4 w-4 rounded-full bg-background shadow-sm transition-transform motion-reduce:transition-none",
                    config.enabled ? "translate-x-6" : "translate-x-1",
                  )}
                />
              </button>
            </div>
          </div>

          <div className="space-y-1">
            <p className="text-xs font-medium text-foreground">
              {t("endpointLabel")}
            </p>
            <div className="flex flex-wrap items-center gap-2">
              <code className="break-all rounded-[var(--radius-control)] border border-border bg-background px-2 py-1 font-mono text-xs text-foreground">
                POST /{config.endpointPath}
              </code>
              <Button
                type="button"
                variant="secondary"
                className="gap-1 px-2 text-xs"
                onClick={() =>
                  void copyText(`/${config.endpointPath}`, t("endpointCopied"))
                }
              >
                <Copy className="h-3.5 w-3.5" aria-hidden="true" />
                {t("endpointCopy")}
              </Button>
            </div>
          </div>

          <dl className="grid gap-x-6 gap-y-3 text-xs tabular-nums sm:grid-cols-2">
            <div>
              <dt className="text-muted-foreground">{t("secretLabel")}</dt>
              <dd className="font-mono text-foreground">
                {config.secretPrefix
                  ? t("secretMasked", { prefix: config.secretPrefix })
                  : "—"}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">{t("rotatedLabel")}</dt>
              <dd className="text-foreground">
                {config.secretRotatedAt
                  ? formatDateTime(config.secretRotatedAt, locale)
                  : "—"}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">
                {t("lastReceivedLabel")}
              </dt>
              <dd className="text-foreground">
                {config.lastReceivedAt
                  ? formatDateTime(config.lastReceivedAt, locale)
                  : t("neverReceived")}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">
                {t("replayWindowLabel")}
              </dt>
              <dd className="text-foreground">
                {t("replayWindowValue", {
                  seconds: formatNumber(
                    Number(config.replayWindowSeconds),
                    locale,
                  ),
                })}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">
                {t("timestampHeaderLabel")}
              </dt>
              <dd className="font-mono text-foreground">
                {config.timestampHeader}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">
                {t("signatureHeaderLabel")}
              </dt>
              <dd className="font-mono text-foreground">
                {config.signatureHeader}
              </dd>
            </div>
          </dl>

          <details className="rounded-[var(--radius-control)] border border-border bg-background px-3 py-2 text-xs">
            <summary className="w-fit cursor-pointer rounded-sm font-medium text-foreground underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
              {t("signingGuideTitle")}
            </summary>
            <div className="mt-3 space-y-3">
              <div>
                <p className="text-muted-foreground">{t("signingGuideBody")}</p>
                <p className="mt-2 font-medium text-foreground">
                  {t("signingFormulaLabel")}
                </p>
                <pre className="mt-1 overflow-x-auto rounded-[var(--radius-control)] border border-border bg-muted/40 p-2 font-mono text-[11px] text-foreground">
                  <code>{SIGNING_FORMULA}</code>
                </pre>
              </div>
              <div>
                <p className="font-medium text-foreground">
                  {t("payloadExampleLabel")}
                </p>
                <pre className="mt-1 overflow-x-auto rounded-[var(--radius-control)] border border-border bg-muted/40 p-2 font-mono text-[11px] text-foreground">
                  <code>{PAYLOAD_EXAMPLE}</code>
                </pre>
                <p className="mt-1 text-muted-foreground">{t("payloadNote")}</p>
              </div>
            </div>
          </details>

          <div className="flex flex-wrap gap-2">
            <Button
              type="button"
              variant="secondary"
              className="px-3 text-xs"
              onClick={() => setRotateOpen(true)}
              disabled={rotate.isPending}
            >
              {rotate.isPending ? t("rotating") : t("rotate")}
            </Button>
            <Button
              type="button"
              variant="danger"
              className="px-3 text-xs"
              onClick={() => setRemoveOpen(true)}
              disabled={remove.isPending}
            >
              {remove.isPending ? t("removing") : t("remove")}
            </Button>
          </div>
        </div>
      )}

      <ConfirmDialog
        open={rotateOpen}
        onOpenChange={setRotateOpen}
        title={t("rotateTitle")}
        description={t("rotateDescription")}
        confirmLabel={t("rotateConfirm")}
        onConfirm={confirmRotate}
        destructive
      />
      <ConfirmDialog
        open={removeOpen}
        onOpenChange={setRemoveOpen}
        title={t("removeTitle")}
        description={t("removeDescription")}
        confirmLabel={t("removeConfirm")}
        onConfirm={confirmRemove}
        destructive
      />
    </section>
  );
}
