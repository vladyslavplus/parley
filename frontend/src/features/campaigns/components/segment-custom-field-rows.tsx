"use client";

import { Plus, Trash2 } from "lucide-react";
import { useTranslations } from "next-intl";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SimpleSelect, type SelectOptionItem } from "@/components/ui/select";
import { LIMITS } from "@/constants/limits";
import {
  CUSTOM_FIELD_TYPES,
  type CustomFieldDefinition,
} from "@/features/crm/types";
import {
  createEmptyCustomFieldRow,
  type SegmentCustomFieldFormValue,
} from "@/features/campaigns/lib/segment-definition";
import {
  operatorRequiresValue,
  operatorsForFieldType,
  SEGMENT_CUSTOM_FIELD_OPERATOR_LIST,
  SEGMENT_CUSTOM_FIELD_OPERATORS,
  type SegmentCustomFieldOperator,
} from "@/features/campaigns/types";
import { cn } from "@/lib/utils";

const OPERATOR_LABEL_KEYS = {
  [SEGMENT_CUSTOM_FIELD_OPERATORS.eq]: "customFieldOperators.eq",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.neq]: "customFieldOperators.neq",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.contains]: "customFieldOperators.contains",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.gt]: "customFieldOperators.gt",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.gte]: "customFieldOperators.gte",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.lt]: "customFieldOperators.lt",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.lte]: "customFieldOperators.lte",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.isSet]: "customFieldOperators.isSet",
  [SEGMENT_CUSTOM_FIELD_OPERATORS.isNotSet]: "customFieldOperators.isNotSet",
} as const satisfies Record<SegmentCustomFieldOperator, string>;

export interface SegmentCustomFieldRowErrors {
  message?: string;
  key?: { message?: string };
  operator?: { message?: string };
  value?: { message?: string };
}

interface Props {
  rows: SegmentCustomFieldFormValue[];
  definitions: CustomFieldDefinition[];
  onChange: (rows: SegmentCustomFieldFormValue[]) => void;
  errors?: Array<SegmentCustomFieldRowErrors | undefined>;
}

function CustomFieldRow({
  row,
  activeDefinitions,
  definitionsByKey,
  onChange,
  onRemove,
  errors,
}: {
  row: SegmentCustomFieldFormValue;
  activeDefinitions: CustomFieldDefinition[];
  definitionsByKey: Map<string, CustomFieldDefinition>;
  onChange: (patch: Partial<SegmentCustomFieldFormValue>) => void;
  onRemove: () => void;
  errors?: SegmentCustomFieldRowErrors;
}) {
  const t = useTranslations("campaigns.audience.fields");
  const definition = definitionsByKey.get(row.key);
  const allOperators = definition
    ? operatorsForFieldType(definition.fieldType)
    : row.key
      ? SEGMENT_CUSTOM_FIELD_OPERATOR_LIST
      : [];
  const fieldOptions: SelectOptionItem[] = activeDefinitions.map((item) => ({
    value: item.key,
    label: item.label,
  }));
  if (row.key && !activeDefinitions.some((item) => item.key === row.key)) {
    fieldOptions.push({
      value: row.key,
      label: definition
        ? `${definition.label} ${t("customFieldRow.archived")}`
        : row.key,
    });
  }
  const operatorOptions: SelectOptionItem[] = allOperators.map((operator) => {
    const key = OPERATOR_LABEL_KEYS[operator];
    return { value: operator, label: key ? t(key) : operator };
  });
  const hasValue = row.operator !== "" && operatorRequiresValue(row.operator);
  const fieldType = definition?.fieldType ?? CUSTOM_FIELD_TYPES.text;
  const rowError =
    errors?.key?.message ??
    errors?.operator?.message ??
    errors?.value?.message ??
    errors?.message;

  function changeField(key: string) {
    const nextDefinition = definitionsByKey.get(key);
    const operators = nextDefinition
      ? operatorsForFieldType(nextDefinition.fieldType)
      : [];
    onChange({ key, operator: operators[0] ?? "", value: "" });
  }

  function renderValueControl() {
    if (!hasValue) return null;
    if (fieldType === CUSTOM_FIELD_TYPES.boolean) {
      return (
        <SimpleSelect
          value={row.value}
          onValueChange={(value) => onChange({ value })}
          options={[
            { value: "true", label: t("customFieldRow.yes") },
            { value: "false", label: t("customFieldRow.no") },
          ]}
          ariaLabel={t("customFieldRow.value")}
          placeholder={t("customFieldRow.selectValue")}
          invalid={Boolean(errors?.value?.message)}
          className="text-xs"
        />
      );
    }
    if (fieldType === CUSTOM_FIELD_TYPES.select) {
      const options: SelectOptionItem[] = (definition?.options ?? []).map(
        (option) => ({ value: option, label: option }),
      );
      if (row.value && !options.some((option) => option.value === row.value)) {
        options.push({ value: row.value, label: row.value });
      }
      return (
        <SimpleSelect
          value={row.value}
          onValueChange={(value) => onChange({ value })}
          options={options}
          ariaLabel={t("customFieldRow.value")}
          placeholder={t("customFieldRow.selectValue")}
          invalid={Boolean(errors?.value?.message)}
          className="text-xs"
        />
      );
    }
    if (fieldType === CUSTOM_FIELD_TYPES.date) {
      return (
        <Input
          type="date"
          aria-label={t("customFieldRow.value")}
          value={row.value}
          maxLength={LIMITS.segmentCustomFieldValueMaxLength}
          invalid={Boolean(errors?.value?.message)}
          onChange={(event) => onChange({ value: event.target.value })}
          className="text-xs"
        />
      );
    }
    if (fieldType === CUSTOM_FIELD_TYPES.number) {
      return (
        <Input
          type="number"
          step="any"
          inputMode="decimal"
          aria-label={t("customFieldRow.value")}
          placeholder={t("customFieldRow.valuePlaceholder")}
          value={row.value}
          maxLength={LIMITS.segmentCustomFieldValueMaxLength}
          invalid={Boolean(errors?.value?.message)}
          onChange={(event) => onChange({ value: event.target.value })}
          className="text-xs"
        />
      );
    }
    return (
      <Input
        type="text"
        aria-label={t("customFieldRow.value")}
        placeholder={t("customFieldRow.valuePlaceholder")}
        value={row.value}
        maxLength={LIMITS.segmentCustomFieldValueMaxLength}
        invalid={Boolean(errors?.value?.message)}
        onChange={(event) => onChange({ value: event.target.value })}
        className="text-xs"
      />
    );
  }

  return (
    <div className="flex flex-col gap-1">
      <div className="flex items-start gap-2">
        <div
          className={cn(
            "grid min-w-0 flex-1 gap-2",
            hasValue
              ? "sm:grid-cols-[minmax(0,1.2fr)_minmax(0,1fr)_minmax(0,1.2fr)]"
              : "sm:grid-cols-2",
          )}
        >
          <SimpleSelect
            value={row.key}
            onValueChange={changeField}
            options={fieldOptions}
            ariaLabel={t("customFieldRow.field")}
            placeholder={t("customFieldRow.fieldPlaceholder")}
            invalid={Boolean(errors?.key?.message)}
            className="text-xs"
          />
          <SimpleSelect
            value={row.operator}
            onValueChange={(operator) => onChange({ operator })}
            options={operatorOptions}
            ariaLabel={t("customFieldRow.operator")}
            placeholder={t("customFieldRow.operatorPlaceholder")}
            disabled={operatorOptions.length === 0}
            invalid={Boolean(errors?.operator?.message)}
            className="text-xs"
          />
          {renderValueControl()}
        </div>
        <Button
          type="button"
          variant="secondary"
          aria-label={t("customFieldRow.remove")}
          title={t("customFieldRow.remove")}
          onClick={onRemove}
          className="h-6 w-6 shrink-0 self-center p-0"
        >
          <Trash2 className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
      </div>
      {rowError ? (
        <p className="text-xs font-medium text-destructive">{rowError}</p>
      ) : null}
    </div>
  );
}

export function SegmentCustomFieldRows({
  rows,
  definitions,
  onChange,
  errors,
}: Props) {
  const t = useTranslations("campaigns.audience.fields");
  const activeDefinitions = definitions
    .filter((definition) => !definition.archivedAt)
    .sort((a, b) => Number(a.position) - Number(b.position));
  const definitionsByKey = new Map(
    definitions.map((definition) => [definition.key, definition]),
  );
  const canAdd =
    activeDefinitions.length > 0 &&
    rows.length < LIMITS.segmentCustomFieldMaxCount;

  function updateRow(id: string, patch: Partial<SegmentCustomFieldFormValue>) {
    onChange(rows.map((row) => (row.id === id ? { ...row, ...patch } : row)));
  }

  function addRow() {
    onChange([...rows, createEmptyCustomFieldRow()]);
  }

  function removeRow(id: string) {
    onChange(rows.filter((row) => row.id !== id));
  }

  return (
    <div className="flex flex-col gap-2">
      {rows.map((row, index) => (
        <CustomFieldRow
          key={row.id}
          row={row}
          activeDefinitions={activeDefinitions}
          definitionsByKey={definitionsByKey}
          onChange={(patch) => updateRow(row.id, patch)}
          onRemove={() => removeRow(row.id)}
          errors={errors?.[index]}
        />
      ))}
      <div className="flex flex-wrap items-center gap-2">
        <Button
          type="button"
          variant="secondary"
          className="gap-1.5 px-3 text-xs"
          disabled={!canAdd}
          onClick={addRow}
        >
          <Plus className="h-3.5 w-3.5" aria-hidden="true" />
          {t("customFieldRow.add")}
        </Button>
        {activeDefinitions.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {t("customFieldRow.noFields")}
          </p>
        ) : null}
      </div>
    </div>
  );
}
