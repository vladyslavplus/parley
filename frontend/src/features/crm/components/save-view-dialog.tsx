"use client";

import { Loader2 } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState, type SyntheticEvent } from "react";

import { FormField } from "@/components/forms/form-field";
import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Modal, ModalFooter } from "@/components/ui/modal";
import { LIMITS } from "@/constants/limits";
import { describeError, toApiError } from "@/lib/errors";

const SAVE_VIEW_FORM_ID = "save-view-form";

export interface SaveViewDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description: string;
  submitLabel: string;
  initialName?: string;
  initialShared?: boolean;
  canShare: boolean;
  onSubmit: (values: { name: string; isShared: boolean }) => Promise<void>;
}

// Name and organization sharing of a saved view. Mounted only while open, so
// every opening starts from a clean form.
export function SaveViewDialog({
  open,
  onOpenChange,
  ...formProps
}: SaveViewDialogProps) {
  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={formProps.title}
      description={formProps.description}
      size="sm"
    >
      {open ? (
        <SaveViewForm onOpenChange={onOpenChange} {...formProps} />
      ) : null}
    </Modal>
  );
}

function SaveViewForm({
  submitLabel,
  initialName = "",
  initialShared = false,
  canShare,
  onSubmit,
  onOpenChange,
}: Omit<SaveViewDialogProps, "open" | "title" | "description">) {
  const t = useTranslations("crm.savedViews");
  const tErrors = useTranslations("errors.kinds");
  const [name, setName] = useState(initialName);
  const [isShared, setIsShared] = useState(initialShared);
  const [pending, setPending] = useState(false);
  const [serverError, setServerError] = useState<string | null>(null);

  const trimmed = name.trim();
  const effectiveShared = canShare ? isShared : initialShared;
  const isDirty =
    trimmed !== initialName.trim() || effectiveShared !== initialShared;
  const canSubmit = trimmed.length > 0 && isDirty && !pending;

  async function handleSubmit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!canSubmit) return;
    setPending(true);
    setServerError(null);
    try {
      await onSubmit({ name: trimmed, isShared: effectiveShared });
      onOpenChange(false);
    } catch (caught) {
      setServerError(
        describeError(toApiError(caught), (kind) => tErrors(kind)),
      );
    } finally {
      setPending(false);
    }
  }

  return (
    <form
      id={SAVE_VIEW_FORM_ID}
      onSubmit={handleSubmit}
      noValidate
      className="flex flex-col gap-4"
    >
      {serverError ? <Alert tone="error">{serverError}</Alert> : null}

      <FormField label={t("dialog.nameLabel")} required>
        <Input
          value={name}
          onChange={(event) => setName(event.target.value)}
          maxLength={LIMITS.savedViewNameMaxLength}
          placeholder={t("dialog.namePlaceholder")}
          autoComplete="off"
        />
      </FormField>

      {canShare ? (
        <div className="flex items-start gap-2">
          <input
            id="save-view-shared"
            type="checkbox"
            checked={isShared}
            onChange={(event) => setIsShared(event.target.checked)}
            className="mt-0.5 h-3.5 w-3.5 rounded border-input text-primary focus:ring-ring"
          />
          <label
            htmlFor="save-view-shared"
            className="space-y-0.5 text-xs cursor-pointer"
          >
            <span className="block font-medium text-foreground">
              {t("dialog.shareLabel")}
            </span>
            <span className="block text-muted-foreground">
              {t("dialog.shareHint")}
            </span>
          </label>
        </div>
      ) : null}

      <ModalFooter>
        <Button
          type="submit"
          form={SAVE_VIEW_FORM_ID}
          disabled={!canSubmit}
          className="w-full gap-1.5"
        >
          {pending ? (
            <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
          ) : null}
          <span>{submitLabel}</span>
        </Button>
      </ModalFooter>
    </form>
  );
}
