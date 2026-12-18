"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Loader2 } from "lucide-react";
import { useTranslations } from "next-intl";
import { useEffect, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";

import { FormField } from "@/components/forms/form-field";
import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Modal, ModalFooter } from "@/components/ui/modal";
import { LIMITS } from "@/constants/limits";
import { useErrorText } from "@/features/campaigns/hooks/use-error-text";
import { useSuppressionMutations } from "@/features/campaigns/hooks/use-suppressions";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { showSuccessToast } from "@/lib/toasts";
import { email } from "@/lib/validation/fields";

const FORM_ID = "add-suppression-form";

const suppressionSchema = (t: Parameters<typeof email>[0]) =>
  z.object({ email: email(t) });

type SuppressionValues = z.infer<ReturnType<typeof suppressionSchema>>;

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

export function AddSuppressionDialog({ open, onOpenChange }: Props) {
  const t = useTranslations("campaigns.suppressions.add");
  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("title")}
      description={t("description")}
    >
      {/* Mounted only while open, so every opening starts from a clean form. */}
      {open ? <AddSuppressionForm onDone={() => onOpenChange(false)} /> : null}
    </Modal>
  );
}

function AddSuppressionForm({ onDone }: { onDone: () => void }) {
  const t = useTranslations("campaigns.suppressions.add");
  const tValidation = useTranslations("validation");
  const errorText = useErrorText();
  const { create } = useSuppressionMutations();
  const [attempt] = useState(() => new AttemptKey());
  const [serverError, setServerError] = useState<string | null>(null);
  const alertRef = useRef<HTMLDivElement>(null);

  const form = useForm<SuppressionValues>({
    resolver: zodResolver(suppressionSchema(tValidation)),
    defaultValues: { email: "" },
    mode: "onTouched",
    reValidateMode: "onChange",
  });
  const {
    register,
    handleSubmit,
    formState: { errors, isDirty, isSubmitting },
  } = form;

  useEffect(() => {
    if (serverError) alertRef.current?.focus();
  }, [serverError]);

  const onSubmit = handleSubmit(async (values) => {
    setServerError(null);
    const address = values.email.trim();
    try {
      const created = await create(address, attempt.next(address));
      attempt.finish();
      showSuccessToast(t("created", { email: created.email }));
      onDone();
    } catch (caught) {
      setServerError(errorText(caught));
    }
  });

  return (
    <>
      <form
        id={FORM_ID}
        onSubmit={onSubmit}
        noValidate
        className="flex flex-col gap-4"
      >
        {serverError ? (
          <Alert ref={alertRef} tone="error">
            {serverError}
          </Alert>
        ) : null}
        <FormField
          label={t("email")}
          error={errors.email?.message}
          hint={t("emailHint")}
          required
        >
          <Input
            type="email"
            autoComplete="off"
            maxLength={LIMITS.emailMaxLength}
            placeholder={t("emailPlaceholder")}
            {...register("email")}
          />
        </FormField>
      </form>
      <ModalFooter>
        <Button
          type="submit"
          form={FORM_ID}
          className="w-full gap-1.5"
          disabled={!isDirty || isSubmitting}
        >
          {isSubmitting ? (
            <Loader2
              className="h-3.5 w-3.5 animate-spin motion-reduce:animate-none"
              aria-hidden="true"
            />
          ) : null}
          {t("submit")}
        </Button>
      </ModalFooter>
    </>
  );
}
