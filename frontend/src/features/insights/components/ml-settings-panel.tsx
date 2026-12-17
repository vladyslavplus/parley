"use client";

import { useLocale, useTranslations } from "next-intl";
import { useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { FormField } from "@/components/forms/form-field";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { SimpleSelect } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { ROUTES } from "@/constants/routes";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { toNumber } from "@/features/campaigns/types";
import { ScoringFreshnessBadge } from "@/features/insights/components/scoring-freshness-badge";
import {
  useMlSettings,
  useSaveMlSettings,
  type SaveMlSettingsInput,
} from "@/features/insights/hooks/use-insights";
import {
  useScoringModels,
  useScoringStatus,
} from "@/features/insights/hooks/use-scoring";
import {
  resolveMlConflict,
  type MlConflictResolution,
  type MlSettingField,
} from "@/features/insights/lib/ml-conflict";
import { learnerKeyOf } from "@/features/insights/lib/scoring";
import type {
  MlSettings,
  ScoringModel,
  ScoringStatus,
} from "@/features/insights/types";
import { Link } from "@/i18n/navigation";
import { toApiError } from "@/lib/errors";
import { formatDateTime, formatNumber } from "@/lib/formatters";
import { showErrorToast, showSuccessToast } from "@/lib/toasts";
import { cn } from "@/lib/utils";

const SCORING_KINDS = ["uplift", "clv"] as const;

// Sentinel for "follow the service default model". Saved as `null`.
const FOLLOW_DEFAULT = "__follow_default__";
// Server-side economic amounts carry at most two decimals, typed with either a
// dot or a comma as the decimal separator.
const ECONOMIC_AMOUNT_PATTERN = /^\d+([.,]\d{1,2})?$/;

function amountText(value: number | string | null | undefined): string {
  return value === null || value === undefined ? "" : String(toNumber(value));
}

function parseContactCost(raw: string): number | null {
  const trimmed = raw.trim();
  if (!ECONOMIC_AMOUNT_PATTERN.test(trimmed)) return null;
  const amount = Number(trimmed.replace(",", "."));
  return amount >= 0 && amount <= LIMITS.mlEconomicAmountMax ? amount : null;
}

function parseConversionValue(raw: string): {
  valid: boolean;
  value: number | null;
} {
  const trimmed = raw.trim();
  if (trimmed === "") return { valid: true, value: null };
  if (!ECONOMIC_AMOUNT_PATTERN.test(trimmed)) {
    return { valid: false, value: null };
  }
  const amount = Number(trimmed.replace(",", "."));
  return amount > 0 && amount <= LIMITS.mlEconomicAmountMax
    ? { valid: true, value: amount }
    : { valid: false, value: null };
}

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
  const locale = useLocale();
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
  const [clvModelChoice, setClvModelChoice] = useState<string | null>(null);
  const [costChoice, setCostChoice] = useState<string | null>(null);
  const [conversionChoice, setConversionChoice] = useState<string | null>(null);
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
  const clvModels = (models.data ?? []).filter((model) => model.kind === "clv");
  const serverModel = server.activeUpliftVersion ?? FOLLOW_DEFAULT;
  const serverClvModel = server.activeClvVersion ?? FOLLOW_DEFAULT;
  const current = choice ?? server.mlEnabled;
  const currentModel = modelChoice ?? serverModel;
  const currentClvModel = clvModelChoice ?? serverClvModel;
  const currentVersion = version ?? server.version;
  const costText = costChoice ?? amountText(server.contactCost);
  const conversionText =
    conversionChoice ?? amountText(server.defaultConversionValue);
  const costAmount = parseContactCost(costText);
  const conversion = parseConversionValue(conversionText);
  const serverCost = toNumber(server.contactCost);
  const serverConversion =
    server.defaultConversionValue === null ||
    server.defaultConversionValue === undefined
      ? null
      : toNumber(server.defaultConversionValue);
  const costDirty = costAmount !== null && costAmount !== serverCost;
  const conversionDirty =
    conversion.valid && conversion.value !== serverConversion;
  const dirty =
    current !== server.mlEnabled ||
    currentModel !== serverModel ||
    currentClvModel !== serverClvModel ||
    costDirty ||
    conversionDirty;
  const amountMax = formatNumber(LIMITS.mlEconomicAmountMax, locale);
  const costError =
    costAmount === null
      ? t("economics.contactCostInvalid", { max: amountMax })
      : null;
  const conversionError = conversion.valid
    ? null
    : t("economics.conversionValueInvalid", { max: amountMax });

  function stateText(enabled: boolean) {
    return enabled ? t("state.on") : t("state.off");
  }

  // The server's current value of a setting that changed elsewhere, in words.
  function conflictValue(field: MlSettingField, snapshot: MlSettings): string {
    switch (field) {
      case "mlEnabled":
        return stateText(snapshot.mlEnabled);
      case "activeUpliftVersion":
        return snapshot.activeUpliftVersion ?? t("model.followServiceDefault");
      case "activeClvVersion":
        return snapshot.activeClvVersion ?? t("model.followServiceDefault");
      case "contactCost":
        return amountText(snapshot.contactCost);
      case "defaultConversionValue":
        return snapshot.defaultConversionValue === null ||
          snapshot.defaultConversionValue === undefined
          ? t("conflict.values.unset")
          : amountText(snapshot.defaultConversionValue);
    }
  }

  // One option of the uplift model select: version, learner, the service default
  // marker, then the state. Unavailable versions are listed but cannot be chosen.
  function modelOptionLabel(model: ScoringModel) {
    const learner = learnerKeyOf(model.learner);
    return [
      model.version,
      learner ? tLearners(`${learner}.label`) : null,
      model.isOrganizationOwned ? tScoring("registry.organizationOwned") : null,
      model.isDefault ? tScoring("serviceDefault") : null,
      model.isActive ? t("model.inUse") : null,
      model.isAvailable ? null : t("model.unavailable"),
    ]
      .filter(Boolean)
      .join(" · ");
  }

  async function onSave() {
    if (costAmount === null || !conversion.valid) return;
    try {
      const payload: SaveMlSettingsInput = {
        mlEnabled: current,
        version: toNumber(currentVersion),
        // Sent only when the admin changed the choice: an untouched selector
        // keeps the stored value.
        ...(currentModel === serverModel
          ? {}
          : {
              activeUpliftVersion:
                currentModel === FOLLOW_DEFAULT ? null : currentModel,
            }),
        ...(currentClvModel === serverClvModel
          ? {}
          : {
              activeClvVersion:
                currentClvModel === FOLLOW_DEFAULT ? null : currentClvModel,
            }),
        ...(costDirty ? { contactCost: costAmount } : {}),
        ...(conversionDirty
          ? { defaultConversionValue: conversion.value }
          : {}),
      };
      await save.mutateAsync(payload);
      setChoice(null);
      setModelChoice(null);
      setClvModelChoice(null);
      setCostChoice(null);
      setConversionChoice(null);
      setVersion(null);
      setConflict(null);
      showSuccessToast(t("saved"));
    } catch (error) {
      const code = toApiError(error).code;
      if (code === ERROR_CODES.mlSettingsModelUnknown) {
        showErrorToast(t("errors.modelUnknown"));
        return;
      }
      if (
        code === ERROR_CODES.mlSettingsContactCostInvalid ||
        code === ERROR_CODES.mlSettingsConversionValueInvalid
      ) {
        showErrorToast(errorText(error));
        return;
      }
      if (code !== ERROR_CODES.mlSettingsVersionConflict) {
        showErrorToast(errorText(error));
        return;
      }
      // The settings changed elsewhere: reload them, keep only the admin's raw
      // drafts (an untouched field stays null and follows the reloaded server
      // value), and let them save again on purpose.
      try {
        const fresh = await query.refetch();
        if (fresh.data) {
          const resolution = resolveMlConflict(server, fresh.data, choice);
          setChoice(resolution.desiredEnabled);
          setVersion(resolution.version);
          setConflict(resolution);
        } else if (fresh.error) {
          showErrorToast(errorText(fresh.error));
        } else {
          showErrorToast(t("conflict.generic"));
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
        <div>
          <label
            htmlFor="ml-clv-model"
            className="text-sm font-medium text-foreground"
          >
            {t("clvModel.label")}
          </label>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t("clvModel.help")}
          </p>
        </div>
        <SimpleSelect
          id="ml-clv-model"
          ariaLabel={t("clvModel.label")}
          value={currentClvModel}
          onValueChange={setClvModelChoice}
          className="max-w-md"
          options={[
            {
              value: FOLLOW_DEFAULT,
              label: t("model.followServiceDefault"),
            },
            ...clvModels.map((model) => ({
              value: model.version,
              label: modelOptionLabel(model),
              disabled: !model.isAvailable,
            })),
          ]}
        />
        <p className="text-xs text-muted-foreground">
          {server.effectiveClvVersion
            ? t("clvModel.effective", { version: server.effectiveClvVersion })
            : t("clvModel.none")}
        </p>
      </div>

      <div className="space-y-4 rounded-[var(--radius-card)] border border-border bg-background p-4">
        <div>
          <h2 className="text-sm font-semibold text-foreground">
            {t("economics.title")}
          </h2>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t("economics.help")}
          </p>
        </div>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            label={t("economics.contactCost")}
            hint={t("economics.contactCostHint", { max: amountMax })}
            error={costError ?? undefined}
            required
          >
            <Input
              inputMode="decimal"
              value={costText}
              placeholder={t("economics.contactCostPlaceholder")}
              onChange={(event) => setCostChoice(event.target.value)}
            />
          </FormField>
          <FormField
            label={t("economics.conversionValue")}
            hint={t("economics.conversionValueHint")}
            error={conversionError ?? undefined}
          >
            <Input
              inputMode="decimal"
              value={conversionText}
              placeholder={t("economics.conversionValuePlaceholder")}
              onChange={(event) => setConversionChoice(event.target.value)}
            />
          </FormField>
        </div>
        <p className="text-xs text-muted-foreground">
          {t("economics.currencyNote", {
            currency: server.currency,
          })}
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

      {conflict ? (
        <Alert tone="warning">
          {conflict.changedFields.length === 0 ? (
            t("conflict.generic")
          ) : (
            <div className="space-y-1">
              <p>{t("conflict.changed")}</p>
              <ul className="list-disc space-y-0.5 pl-4">
                {conflict.changedFields.map((field) => (
                  <li key={field}>
                    {t("conflict.item", {
                      setting: t(`conflict.fields.${field}`),
                      value: conflictValue(field, conflict.server),
                    })}
                  </li>
                ))}
              </ul>
            </div>
          )}
        </Alert>
      ) : null}

      <div>
        <Button
          type="button"
          onClick={() => void onSave()}
          disabled={
            !dirty || costAmount === null || !conversion.valid || save.isPending
          }
        >
          {save.isPending ? t("saving") : t("save")}
        </Button>
      </div>
    </div>
  );
}
