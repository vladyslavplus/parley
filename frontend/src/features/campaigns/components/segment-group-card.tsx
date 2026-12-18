"use client";

import { Plus, Trash2, X } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import {
  SegmentedControl,
  type SegmentedOption,
} from "@/components/ui/segmented-control";
import { LIMITS } from "@/constants/limits";
import {
  SegmentCustomFieldRows,
  type SegmentCustomFieldRowErrors,
} from "@/features/campaigns/components/segment-custom-field-rows";
import {
  createEmptyGroup,
  normalizeCountryCode,
  type SegmentGroupFormValues,
} from "@/features/campaigns/lib/segment-definition";
import {
  SEGMENT_MATCH_MODES,
  type SegmentMatchMode,
} from "@/features/campaigns/types";
import { OwnerPicker } from "@/features/crm/components/owner-picker";
import type { OwnerOption } from "@/features/crm/hooks/use-owners";
import type { CustomFieldDefinition, Tag } from "@/features/crm/types";
import type { PipelineStage } from "@/features/deals/types";
import {
  CLV_SEGMENT_CODES,
  clvSegmentLabelKey,
  SEGMENT_CODES,
  segmentLabelKey,
  UPLIFT_SEGMENT_CODES,
  upliftSegmentLabelKey,
} from "@/features/insights/lib/codes";
import { cn } from "@/lib/utils";

export interface SegmentGroupLookups {
  tags: Tag[];
  owners: OwnerOption[];
  customFields: CustomFieldDefinition[];
  stages: PipelineStage[];
  stagesLoading: boolean;
}

export interface SegmentGroupErrors {
  message?: string;
  daysSinceLastOrder?: { message?: string };
  customFields?: Array<SegmentCustomFieldRowErrors | undefined>;
  groups?: Array<SegmentGroupErrors | undefined>;
}

interface Props {
  group: SegmentGroupFormValues;
  depth: number;
  totalNodes: number;
  lookups: SegmentGroupLookups;
  onChange: (next: SegmentGroupFormValues) => void;
  onRemove?: () => void;
  errors?: SegmentGroupErrors;
}

function toggleListValue(values: string[], value: string): string[] {
  return values.includes(value)
    ? values.filter((item) => item !== value)
    : [...values, value];
}

function RemovableChip({
  label,
  removeLabel,
  onRemove,
}: {
  label: string;
  removeLabel: string;
  onRemove: () => void;
}) {
  return (
    <span className="inline-flex h-7 max-w-full items-center gap-1 rounded-full border border-border bg-muted pl-2.5 pr-1 text-xs text-foreground">
      <span className="min-w-0 truncate">{label}</span>
      <button
        type="button"
        onClick={onRemove}
        aria-label={removeLabel}
        className="flex h-5 w-5 shrink-0 cursor-pointer items-center justify-center rounded-full text-muted-foreground transition-colors hover:bg-background hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring"
      >
        <X className="h-3 w-3" aria-hidden="true" />
      </button>
    </span>
  );
}

function TogglePill({
  label,
  selected,
  onToggle,
}: {
  label: string;
  selected: boolean;
  onToggle: () => void;
}) {
  return (
    <button
      type="button"
      aria-pressed={selected}
      onClick={onToggle}
      className={cn(
        "h-7 cursor-pointer rounded-full border px-2.5 text-xs transition-colors focus-visible:outline-2 focus-visible:outline-ring",
        selected
          ? "border-primary bg-primary text-primary-foreground"
          : "border-border bg-muted text-foreground hover:bg-background",
      )}
    >
      {label}
    </button>
  );
}

function FilterSection({
  label,
  hint,
  error,
  className,
  children,
}: {
  label: string;
  hint?: string;
  error?: string;
  className?: string;
  children: ReactNode;
}) {
  return (
    <fieldset className={cn("min-w-0 space-y-1.5", className)}>
      <legend className="text-xs font-medium text-foreground">{label}</legend>
      {hint && !error ? (
        <p className="text-xs leading-relaxed text-muted-foreground">{hint}</p>
      ) : null}
      {children}
      {error ? (
        <p className="text-xs font-medium text-destructive">{error}</p>
      ) : null}
    </fieldset>
  );
}

function OwnerChips({
  ids,
  owners,
  onRemove,
}: {
  ids: string[];
  owners: OwnerOption[];
  onRemove: (id: string) => void;
}) {
  const t = useTranslations("campaigns.audience.fields");
  return (
    <>
      {ids.map((id) => {
        const owner = owners.find((item) => item.id === id);
        const label = owner?.displayName || owner?.email || t("ownerFallback");
        return (
          <RemovableChip
            key={id}
            label={label}
            removeLabel={t("removeValue", { value: label })}
            onRemove={() => onRemove(id)}
          />
        );
      })}
    </>
  );
}

export function SegmentGroupCard({
  group,
  depth,
  totalNodes,
  lookups,
  onChange,
  onRemove,
  errors,
}: Props) {
  const t = useTranslations("campaigns.audience.fields");
  const tInsights = useTranslations("insights");
  const [countryInput, setCountryInput] = useState("");
  const [countryInvalid, setCountryInvalid] = useState(false);

  function patch(partial: Partial<SegmentGroupFormValues>) {
    onChange({ ...group, ...partial });
  }

  function patchList(
    field:
      | "tagIds"
      | "rfmSegments"
      | "clvSegments"
      | "upliftSegments"
      | "dealStageIds",
    value: string,
  ) {
    const next = { ...group };
    next[field] = toggleListValue(group[field], value);
    onChange(next);
  }

  function addCountry() {
    if (countryInput.trim() === "") return;
    const code = normalizeCountryCode(countryInput);
    if (!code) {
      setCountryInvalid(true);
      return;
    }
    setCountryInvalid(false);
    setCountryInput("");
    if (!group.countryCodes.includes(code)) {
      patch({ countryCodes: [...group.countryCodes, code] });
    }
  }

  function addGroup() {
    const childMatch =
      group.match === SEGMENT_MATCH_MODES.all
        ? SEGMENT_MATCH_MODES.any
        : SEGMENT_MATCH_MODES.all;
    patch({ groups: [...group.groups, createEmptyGroup(childMatch)] });
  }

  function replaceGroup(index: number, next: SegmentGroupFormValues) {
    patch({
      groups: group.groups.map((child, childIndex) =>
        childIndex === index ? next : child,
      ),
    });
  }

  function removeGroup(index: number) {
    patch({
      groups: group.groups.filter((_, childIndex) => childIndex !== index),
    });
  }

  const matchOptions: readonly SegmentedOption<SegmentMatchMode>[] = [
    { value: SEGMENT_MATCH_MODES.all, label: t("group.matchAll") },
    { value: SEGMENT_MATCH_MODES.any, label: t("group.matchAny") },
  ];
  const knownStageIds = new Set(lookups.stages.map((stage) => stage.id));
  const unknownDealStageIds = group.dealStageIds.filter(
    (id) => !knownStageIds.has(id),
  );
  const canAddGroup =
    depth < LIMITS.segmentMaxDepth &&
    group.groups.length < LIMITS.segmentMaxGroupsPerLevel &&
    totalNodes < LIMITS.segmentMaxTotalNodes;

  return (
    <section
      aria-label={depth === 0 ? t("group.rootTitle") : t("group.childTitle")}
      className={cn(
        "flex flex-col gap-4 rounded-[var(--radius-card)] border border-border p-4",
        depth === 0 ? "bg-card" : "bg-muted/30",
      )}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-xs font-semibold text-foreground">
          {depth === 0 ? t("group.rootTitle") : t("group.childTitle")}
        </span>
        <div className="flex items-center gap-2">
          <SegmentedControl<SegmentMatchMode>
            value={group.match}
            options={matchOptions}
            onChange={(match) => patch({ match })}
            ariaLabel={t("group.matchLabel")}
          />
          {onRemove ? (
            <button
              type="button"
              onClick={onRemove}
              aria-label={t("group.remove")}
              title={t("group.remove")}
              className="flex h-6 w-6 shrink-0 cursor-pointer items-center justify-center rounded-[var(--radius-control)] text-muted-foreground hover:bg-background hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring"
            >
              <Trash2 className="h-3.5 w-3.5" aria-hidden="true" />
            </button>
          ) : null}
        </div>
      </div>

      <FilterSection label={t("rfmSegments")} hint={t("rfmSegmentsHint")}>
        <div className="flex flex-wrap gap-1.5">
          {SEGMENT_CODES.map((code) => {
            const key = segmentLabelKey(code);
            const label = key ? tInsights(key) : code;
            return (
              <TogglePill
                key={code}
                label={label}
                selected={group.rfmSegments.includes(code)}
                onToggle={() => patchList("rfmSegments", code)}
              />
            );
          })}
        </div>
      </FilterSection>

      <FilterSection label={t("upliftSegments")} hint={t("upliftSegmentsHint")}>
        <div className="flex flex-wrap gap-1.5">
          {UPLIFT_SEGMENT_CODES.map((code) => {
            const key = upliftSegmentLabelKey(code);
            const label = key ? tInsights(key) : code;
            return (
              <TogglePill
                key={code}
                label={label}
                selected={group.upliftSegments.includes(code)}
                onToggle={() => patchList("upliftSegments", code)}
              />
            );
          })}
        </div>
      </FilterSection>

      <FilterSection label={t("clvSegments")} hint={t("clvSegmentsHint")}>
        <div className="flex flex-wrap gap-1.5">
          {CLV_SEGMENT_CODES.map((code) => {
            const key = clvSegmentLabelKey(code);
            const label = key ? tInsights(key) : code;
            return (
              <TogglePill
                key={code}
                label={label}
                selected={group.clvSegments.includes(code)}
                onToggle={() => patchList("clvSegments", code)}
              />
            );
          })}
        </div>
      </FilterSection>

      <FilterSection label={t("dealStages")} hint={t("dealStagesHint")}>
        {lookups.stages.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {lookups.stagesLoading ? t("loadingDealStages") : t("noDealStages")}
          </p>
        ) : (
          <div className="flex flex-wrap gap-1.5">
            {lookups.stages.map((stage) => (
              <TogglePill
                key={stage.id}
                label={stage.name}
                selected={group.dealStageIds.includes(stage.id)}
                onToggle={() => patchList("dealStageIds", stage.id)}
              />
            ))}
          </div>
        )}
        {!lookups.stagesLoading && unknownDealStageIds.length > 0 ? (
          <div className="flex flex-wrap gap-1.5">
            {unknownDealStageIds.map((id) => {
              const label = t("unknownDealStage");
              return (
                <RemovableChip
                  key={id}
                  label={label}
                  removeLabel={t("removeValue", { value: label })}
                  onRemove={() =>
                    patch({
                      dealStageIds: group.dealStageIds.filter(
                        (stageId) => stageId !== id,
                      ),
                    })
                  }
                />
              );
            })}
          </div>
        ) : null}
      </FilterSection>

      <FilterSection label={t("customFields")} hint={t("customFieldsHint")}>
        <SegmentCustomFieldRows
          rows={group.customFields}
          definitions={lookups.customFields}
          errors={errors?.customFields}
          onChange={(customFields) => patch({ customFields })}
        />
      </FilterSection>

      <div className="grid gap-4 md:grid-cols-2">
        <FilterSection label={t("owners")} hint={t("ownersHint")}>
          <div className="flex flex-col gap-2">
            <OwnerPicker
              value={null}
              allowClear={false}
              placeholder={t("addOwner")}
              ariaLabel={t("addOwner")}
              onChange={(id) => {
                if (id && !group.ownerUserIds.includes(id)) {
                  patch({ ownerUserIds: [...group.ownerUserIds, id] });
                }
              }}
            />
            {group.ownerUserIds.length > 0 ? (
              <div className="flex flex-wrap gap-1.5">
                <OwnerChips
                  ids={group.ownerUserIds}
                  owners={lookups.owners}
                  onRemove={(id) =>
                    patch({
                      ownerUserIds: group.ownerUserIds.filter(
                        (item) => item !== id,
                      ),
                    })
                  }
                />
              </div>
            ) : null}
          </div>
        </FilterSection>

        <FilterSection
          label={t("countries")}
          hint={t("countriesHint")}
          error={countryInvalid ? t("countryInvalid") : undefined}
        >
          <div className="flex flex-col gap-2">
            <Input
              value={countryInput}
              maxLength={LIMITS.segmentCountryCodeLength}
              placeholder={t("countryPlaceholder")}
              aria-label={t("countries")}
              invalid={countryInvalid}
              onChange={(event) => {
                setCountryInput(event.target.value);
                setCountryInvalid(false);
              }}
              onKeyDown={(event) => {
                if (event.key === "Enter") {
                  event.preventDefault();
                  addCountry();
                }
              }}
              onBlur={addCountry}
              className="font-mono uppercase"
            />
            {group.countryCodes.length > 0 ? (
              <div className="flex flex-wrap gap-1.5">
                {group.countryCodes.map((code) => (
                  <RemovableChip
                    key={code}
                    label={code}
                    removeLabel={t("removeValue", { value: code })}
                    onRemove={() =>
                      patch({
                        countryCodes: group.countryCodes.filter(
                          (item) => item !== code,
                        ),
                      })
                    }
                  />
                ))}
              </div>
            ) : null}
          </div>
        </FilterSection>

        <FilterSection label={t("tags")} hint={t("tagsHint")}>
          <div className="flex flex-wrap gap-1.5">
            {lookups.tags.length === 0 ? (
              <span className="text-xs text-muted-foreground">
                {t("noTags")}
              </span>
            ) : (
              lookups.tags.map((tag) => (
                <TogglePill
                  key={tag.id}
                  label={tag.name}
                  selected={group.tagIds.includes(tag.id)}
                  onToggle={() => patchList("tagIds", tag.id)}
                />
              ))
            )}
          </div>
        </FilterSection>

        <FilterSection
          label={t("daysSinceLastOrder")}
          hint={t("daysSinceLastOrderHint")}
          error={errors?.daysSinceLastOrder?.message}
        >
          <Input
            type="number"
            inputMode="numeric"
            min={0}
            max={LIMITS.segmentDaysSinceLastOrderMax}
            aria-label={t("daysSinceLastOrder")}
            placeholder={t("daysPlaceholder")}
            value={group.daysSinceLastOrder}
            invalid={Boolean(errors?.daysSinceLastOrder?.message)}
            onChange={(event) =>
              patch({ daysSinceLastOrder: event.target.value })
            }
          />
        </FilterSection>
      </div>

      {group.groups.length > 0 ? (
        <div className="flex flex-col gap-3 border-l-2 border-border pl-3">
          {group.groups.map((child, index) => (
            <SegmentGroupCard
              key={child.id}
              group={child}
              depth={depth + 1}
              totalNodes={totalNodes}
              lookups={lookups}
              onChange={(next) => replaceGroup(index, next)}
              onRemove={() => removeGroup(index)}
              errors={errors?.groups?.[index]}
            />
          ))}
        </div>
      ) : null}

      {errors?.message || canAddGroup ? (
        <div className="flex flex-wrap items-center justify-between gap-2">
          {errors?.message ? (
            <p role="alert" className="text-xs font-medium text-destructive">
              {errors.message}
            </p>
          ) : (
            <span />
          )}
          {canAddGroup ? (
            <Button
              type="button"
              variant="secondary"
              className="gap-1.5 px-3 text-xs"
              onClick={addGroup}
            >
              <Plus className="h-3.5 w-3.5" aria-hidden="true" />
              {t("group.add")}
            </Button>
          ) : null}
        </div>
      ) : null}
    </section>
  );
}
