"use client";

import { Loader2 } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState, type SyntheticEvent } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Modal, ModalFooter } from "@/components/ui/modal";
import {
  SegmentedControl,
  type SegmentedOption,
} from "@/components/ui/segmented-control";
import { LIMITS } from "@/constants/limits";
import { CrmTagBadge } from "@/features/crm/components/crm-tag-badge";
import { useTags } from "@/features/crm/hooks/use-tags";
import { BULK_TAG_MODES, type BulkTagMode } from "@/features/crm/types";
import { describeError, toApiError } from "@/lib/errors";
import { cn } from "@/lib/utils";

const TAG_FORM_ID = "bulk-tag-contacts-form";

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  selectedCount: number;
  onSubmit: (mode: BulkTagMode, tagIds: string[]) => Promise<void>;
}

// Add or remove tags on the selected contacts. Mounted only while open, so
// every opening starts from a clean selection.
export function BulkTagContactsDialog({
  open,
  onOpenChange,
  selectedCount,
  onSubmit,
}: Props) {
  const t = useTranslations("crm.bulk");
  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("tagDialogTitle")}
      description={t("tagDialogDescription", { count: selectedCount })}
      size="sm"
    >
      {open ? <BulkTagContactsForm onSubmit={onSubmit} /> : null}
    </Modal>
  );
}

function BulkTagContactsForm({
  onSubmit,
}: {
  onSubmit: (mode: BulkTagMode, tagIds: string[]) => Promise<void>;
}) {
  const t = useTranslations("crm.bulk");
  const tErrors = useTranslations("errors.kinds");
  const tagsQuery = useTags({ limit: LIMITS.crmLookupLimit });
  const tags = tagsQuery.data?.items ?? [];
  const [mode, setMode] = useState<BulkTagMode>(BULK_TAG_MODES.add);
  const [selectedTagIds, setSelectedTagIds] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const atLimit = selectedTagIds.length >= LIMITS.bulkTagsMaxCount;
  const tagQueryError = tagsQuery.error
    ? describeError(toApiError(tagsQuery.error), (kind) => tErrors(kind))
    : null;

  const modeOptions: SegmentedOption<BulkTagMode>[] = [
    { value: BULK_TAG_MODES.add, label: t("tagModeAdd") },
    { value: BULK_TAG_MODES.remove, label: t("tagModeRemove") },
  ];

  function toggleTag(tagId: string) {
    setSelectedTagIds((current) =>
      current.includes(tagId)
        ? current.filter((id) => id !== tagId)
        : current.length >= LIMITS.bulkTagsMaxCount
          ? current
          : [...current, tagId],
    );
  }

  async function handleSubmit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    if (selectedTagIds.length === 0 || pending) return;
    setPending(true);
    setErrorMessage(null);
    try {
      await onSubmit(mode, selectedTagIds);
    } catch (caught) {
      setErrorMessage(
        describeError(toApiError(caught), (kind) => tErrors(kind)),
      );
    } finally {
      setPending(false);
    }
  }

  return (
    <form
      id={TAG_FORM_ID}
      onSubmit={handleSubmit}
      noValidate
      className="flex flex-col gap-4"
    >
      {errorMessage ? <Alert tone="error">{errorMessage}</Alert> : null}

      <SegmentedControl
        value={mode}
        options={modeOptions}
        onChange={(next) => {
          setMode(next);
          setErrorMessage(null);
        }}
        ariaLabel={t("tagModeLabel")}
        className="self-start"
      />

      {tagQueryError ? (
        <div className="space-y-2">
          <Alert tone="error">{tagQueryError}</Alert>
          <Button
            type="button"
            variant="secondary"
            onClick={() => void tagsQuery.refetch()}
            className="px-2.5 text-xs"
          >
            {t("retry")}
          </Button>
        </div>
      ) : tagsQuery.isPending && !tagsQuery.data ? (
        <div aria-busy="true" className="flex flex-wrap gap-1.5">
          {Array.from({ length: 4 }).map((_, index) => (
            <span
              key={index}
              className="h-6 w-20 animate-pulse rounded-[var(--radius-control)] bg-muted motion-reduce:animate-none"
            />
          ))}
        </div>
      ) : tags.length === 0 ? (
        <p className="text-xs text-muted-foreground">{t("noTags")}</p>
      ) : (
        <div className="space-y-2">
          <div
            role="group"
            aria-label={t("selectTags")}
            className="flex max-h-56 flex-wrap gap-1.5 overflow-y-auto"
          >
            {tags.map((tag) => {
              const selected = selectedTagIds.includes(tag.id);
              const disabled = !selected && atLimit;
              return (
                <button
                  key={tag.id}
                  type="button"
                  aria-pressed={selected}
                  disabled={disabled}
                  onClick={() => toggleTag(tag.id)}
                  className={cn(
                    "cursor-pointer rounded-[var(--radius-control)] p-0.5 transition-opacity focus-visible:outline-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-40",
                    selected
                      ? "ring-2 ring-ring"
                      : "opacity-65 hover:opacity-100",
                  )}
                >
                  <CrmTagBadge name={tag.name} colorIndex={tag.colorIndex} />
                </button>
              );
            })}
          </div>
          <p className="text-[11px] text-muted-foreground">
            {t("tagSelectLimit", { max: LIMITS.bulkTagsMaxCount })}
          </p>
        </div>
      )}

      <ModalFooter>
        <Button
          type="submit"
          form={TAG_FORM_ID}
          disabled={selectedTagIds.length === 0 || pending}
          className="w-full gap-1.5"
        >
          {pending ? (
            <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
          ) : null}
          <span>
            {mode === BULK_TAG_MODES.remove
              ? t("tagRemoveSubmit")
              : t("tagAddSubmit")}
          </span>
        </Button>
      </ModalFooter>
    </form>
  );
}
