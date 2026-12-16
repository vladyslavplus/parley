"use client";

import { useLocale, useTranslations } from "next-intl";
import { useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { InfoHint } from "@/components/ui/info-hint";
import { SimpleSelect } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { ROUTES } from "@/constants/routes";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { toNumber } from "@/features/campaigns/types";
import { ScoringFreshnessBadge } from "@/features/insights/components/scoring-freshness-badge";
import {
  useMlSettings,
  useSaveMlSettings,
} from "@/features/insights/hooks/use-insights";
import {
  useScoringModels,
  useScoringStatus,
} from "@/features/insights/hooks/use-scoring";
import {
  resolveMlConflict,
  type MlConflictResolution,
} from "@/features/insights/lib/ml-conflict";
import { learnerKeyOf } from "@/features/insights/lib/scoring";
import type { ScoringModel, ScoringStatus } from "@/features/insights/types";
import { Link } from "@/i18n/navigation";
import { toApiError } from "@/lib/errors";
import { formatDateTime, formatNumber } from "@/lib/formatters";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";
import { cn } from "@/lib/utils";

const SCORING_KINDS = ["uplift", "clv"] as const;

// Sentinel for "follow the service default model". Saved as `null`.
const FOLLOW_DEFAULT = "__follow_default__";

function formatLocalHour(hour: number | string, locale: string): string {
  const value = Math.trunc(toNumber(hour));
  return `${formatNumber(value, locale, {
    minimumIntegerDigits: 2,
    useGrouping: false,
  })}:00`;
}

function AutomaticScoringDetails({ status }: { status: ScoringStatus }) {
  const t = useTranslations("insights.scoring.status");
  const locale = useLocale();
  return (
    <div className="space-y-3">
      <div className="space-y-1">
        <div className="flex items-center justify-between gap-4">
          <span className="text-xs font-medium text-foreground">
            {t("automatic")}
          </span>
          <span className="text-xs tabular-nums text-muted-foreground">
            {status.scheduleEnabled ? t("on") : t("off")}
          </span>
        </div>
        <p className="text-xs text-muted-foreground">
          {t(status.scheduleEnabled ? "scheduleEnabled" : "scheduleDisabled", {
            hour: formatLocalHour(status.dailyRunLocalHour, locale),
          })}
        </p>
        {status.ordersChangedAt ? (
          <p className="text-xs tabular-nums text-muted-foreground">
            {t("ordersChanged", {
              when: formatDateTime(status.ordersChangedAt, locale),
            })}
          </p>
        ) : null}
      </div>
      <ul className="space-y-3">
        {SCORING_KINDS.map((kind) => {
          const kindStatus = status[kind];
          return (
            <li
              key={kind}
              className="space-y-1 rounded-[var(--radius-control)] border border-border bg-card/40 p-3"
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="text-xs font-medium text-foreground">
                  {kind === "uplift" ? t("uplift") : t("clv")}
                </span>
                <ScoringFreshnessBadge status={kindStatus} showAge />
              </div>
              <div className="flex flex-wrap gap-x-4 gap-y-0.5 text-[11px] tabular-nums text-muted-foreground">
                <span>
                  {kindStatus.lastCompletedAt
                    ? t("lastCompleted", {
                        when: formatDateTime(
                          kindStatus.lastCompletedAt,
                          locale,
                        ),
                      })
                    : t("neverCompleted")}
                </span>
                {kindStatus.contactsScored !== null ? (
                  <span>
                    {t("contactsScored", {
                      count: Number(kindStatus.contactsScored),
                    })}
                  </span>
                ) : null}
              </div>
            </li>
          );
        })}
      </ul>
      <Link
        href={ROUTES.settingsMlModels}
        className="inline-block text-xs font-medium text-info hover:underline focus-visible:outline-2 focus-visible:outline-ring"
      >
        {t("openRegistry")}
      </Link>
    </div>
  );
}

// The organization's machine learning switch and the uplift model it uses. Admins
// only; the page checks the permission before this renders, and the server checks
// it again on save.
export function MlSettingsPanel() {
  const t = useTranslations("insights.ml");
  const tHints = useTranslations("hints");
  const tLearners = useTranslations("insights.scoring.learners");
  const tScoring = useTranslations("insights.scoring");
  const errorText = useErrorText();
  const query = useMlSettings(true);
  const models = useScoringModels(true);
  const status = useScoringStatus(true);
  const save = useSaveMlSettings();
  // The admin's choices and the version they were made against. Null or undefined
  // means "no choice yet": the controls follow the server.
  const [choice, setChoice] = useState<boolean | null>(null);
  const [modelChoice, setModelChoice] = useState<string | null>(null);
  const [version, setVersion] = useState<number | null>(null);
  const [conflict, setConflict] = useState<MlConflictResolution | null>(null);

  if (query.isPending && !query.data) {
    return (
      <div className="space-y-3" aria-hidden="true">
        <Skeleton className="h-6 w-48" />
        <Skeleton className="h-16 w-full" />
        <Skeleton className="h-16 w-full" />
        <Skeleton className="h-10 w-40" />
      </div>
    );
  }
  if (query.isError && !query.data) {
    return <Alert tone="error">{t("loadFailed")}</Alert>;
  }
  const server = query.data;
  if (!server) return null;

  const uplift = (models.data ?? []).filter((model) => model.kind === "uplift");
  const serverModel = server.activeUpliftVersion ?? FOLLOW_DEFAULT;
  const current = choice ?? server.mlEnabled;
  const currentModel = modelChoice ?? serverModel;
  const currentVersion = version ?? server.version;
  const dirty = current !== server.mlEnabled || currentModel !== serverModel;

  function stateText(enabled: boolean) {
    return enabled ? t("state.on") : t("state.off");
  }

  // One option of the uplift model select: version, learner, the service default
  // marker, then the state. Unavailable versions are listed but cannot be chosen.
  function modelOptionLabel(model: ScoringModel) {
    const learner = learnerKeyOf(model.learner);
    return [
      model.version,
      learner ? tLearners(`${learner}.label`) : null,
      model.isDefault ? tScoring("serviceDefault") : null,
      model.isActive ? t("model.inUse") : null,
      model.isAvailable ? null : t("model.unavailable"),
    ]
      .filter(Boolean)
      .join(" · ");
  }

  async function onSave() {
    try {
      await save.mutateAsync({
        mlEnabled: current,
        version: toNumber(currentVersion),
        // Sent only when the admin changed the model: an untouched selector keeps
        // the stored choice.
        ...(currentModel === serverModel
          ? {}
          : {
              activeUpliftVersion:
                currentModel === FOLLOW_DEFAULT ? null : currentModel,
            }),
      });
      setChoice(null);
      setModelChoice(null);
      setVersion(null);
      setConflict(null);
      showSuccessToast(t("saved"));
    } catch (error) {
      const code = toApiError(error).code;
      if (code === ERROR_CODES.mlSettingsModelUnknown) {
        showErrorToast(t("errors.modelUnknown"));
        return;
      }
      if (code !== ERROR_CODES.mlSettingsVersionConflict) {
        showErrorToast(errorText(error));
        return;
      }
      // The setting changed elsewhere: reload it, keep the admin's choices, and
      // let them save again on purpose.
      try {
        const fresh = await query.refetch();
        if (fresh.data) {
          const resolution = resolveMlConflict(current, fresh.data);
          setChoice(resolution.desiredEnabled);
          setVersion(resolution.version);
          setConflict(resolution);
        }
      } catch (reloadError) {
        showErrorToast(errorText(reloadError));
      }
    }
  }

  return (
    <div className="max-w-2xl space-y-6">
      <div>
        <h1 className="text-xl font-bold tracking-tight text-foreground">
          {t("title")}
        </h1>
        <p className="mt-0.5 flex items-center gap-1.5 text-xs text-muted-foreground">
          <span>{t("subtitle")}</span>
          <InfoHint>{tHints("machineLearning")}</InfoHint>
        </p>
      </div>

      <div className="space-y-4 rounded-[var(--radius-card)] border border-border bg-background p-4">
        <p className="text-xs text-muted-foreground">{t("explanation")}</p>
        <div className="flex items-center justify-between gap-4">
          <span
            id="ml-switch-label"
            className="text-sm font-medium text-foreground"
          >
            {t("switchLabel")}
          </span>
          <div className="flex items-center gap-3">
            <span className="text-xs tabular-nums text-muted-foreground">
              {stateText(current)}
            </span>
            <button
              type="button"
              role="switch"
              aria-checked={current}
              aria-labelledby="ml-switch-label"
              onClick={() => setChoice(!current)}
              className={cn(
                "relative inline-flex h-6 w-11 shrink-0 cursor-pointer items-center rounded-full border border-input transition-colors motion-reduce:transition-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                current ? "bg-primary" : "bg-muted",
              )}
            >
              <span
                aria-hidden="true"
                className={cn(
                  "inline-block h-4 w-4 rounded-full bg-background shadow-sm transition-transform motion-reduce:transition-none",
                  current ? "translate-x-6" : "translate-x-1",
                )}
              />
            </button>
          </div>
        </div>
      </div>

      <div className="space-y-3 rounded-[var(--radius-card)] border border-border bg-background p-4">
        <div>
          <label
            htmlFor="ml-uplift-model"
            className="text-sm font-medium text-foreground"
          >
            {t("model.label")}
          </label>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t("model.help")}
          </p>
        </div>
        <SimpleSelect
          id="ml-uplift-model"
          ariaLabel={t("model.label")}
          value={currentModel}
          onValueChange={setModelChoice}
          className="max-w-md"
          options={[
            { value: FOLLOW_DEFAULT, label: t("model.followServiceDefault") },
            ...uplift.map((model) => ({
              value: model.version,
              label: modelOptionLabel(model),
              // An unavailable version stays visible as history but cannot be
              // chosen; the server refuses it too.
              disabled: !model.isAvailable,
            })),
          ]}
        />
        <p className="text-xs text-muted-foreground">
          {server.effectiveUpliftVersion
            ? t("model.effective", { version: server.effectiveUpliftVersion })
            : t("model.none")}
        </p>
      </div>

      <div className="space-y-3 rounded-[var(--radius-card)] border border-border bg-background p-4">
        <h2 className="text-sm font-semibold text-foreground">
          {tScoring("status.title")}
        </h2>
        {status.isPending && !status.data ? (
          <div className="space-y-2" aria-hidden="true">
            <Skeleton className="h-4 w-40" />
            <Skeleton className="h-16 w-full" />
            <Skeleton className="h-16 w-full" />
          </div>
        ) : status.isError && !status.data ? (
          <Alert tone="error">{tScoring("status.loadFailed")}</Alert>
        ) : status.data ? (
          <AutomaticScoringDetails status={status.data} />
        ) : null}
      </div>

      {conflict?.changedElsewhere ? (
        <Alert tone="warning">
          {t("conflict", {
            state: stateText(conflict.serverEnabled),
            desired: stateText(conflict.desiredEnabled),
          })}
        </Alert>
      ) : null}

      <div>
        <Button
          type="button"
          onClick={() => void onSave()}
          disabled={!dirty || save.isPending}
        >
          {save.isPending ? t("saving") : t("save")}
        </Button>
      </div>
    </div>
  );
}
