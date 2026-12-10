"use client";

import { useTranslations } from "next-intl";
import type { ReactNode } from "react";
import type {
  DefaultValues,
  FieldValues,
  Path,
  UseFormReturn,
} from "react-hook-form";
import type { ZodType } from "zod";

import { ApiForm } from "@/components/forms/api-form";
import { useApiForm } from "@/components/forms/use-api-form";
import { Button } from "@/components/ui/button";
import { Modal } from "@/components/ui/modal";
import { useMe } from "@/lib/api/hooks/use-api";
import { showSuccessToast } from "@/lib/toasts";
import type { ValidationT } from "@/lib/validation/fields";

type CrmQuickCreateNamespace =
  "crm.contacts.quickCreate" | "crm.companies.quickCreate";

interface Props<TValues extends FieldValues> {
  namespace: CrmQuickCreateNamespace;
  formId: string;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onCreated?: (id: string) => void;
  schema: (t: ValidationT) => ZodType<TValues, TValues>;
  defaultValues: DefaultValues<TValues>;
  codeFields?: Partial<Record<string, Path<TValues>>>;
  create: (
    values: TValues,
    ownerUserId: string | null,
  ) => Promise<{ id: string }>;
  children: (form: UseFormReturn<TValues>) => ReactNode;
}

export function CrmQuickCreateDialog<TValues extends FieldValues>({
  namespace,
  formId,
  open,
  onOpenChange,
  onCreated,
  schema,
  defaultValues,
  codeFields,
  create,
  children,
}: Props<TValues>) {
  const t = useTranslations(namespace);
  const tValidation = useTranslations("validation");
  const { data: me } = useMe();

  const { form, onSubmit, formError, alertRef } = useApiForm<TValues>({
    schema: schema((k, v) => tValidation(k, v)),
    defaultValues,
    fields: Object.keys(defaultValues) as Path<TValues>[],
    codeFields,
    submit: async (values) => {
      const created = await create(values, me?.user.id ?? null);
      showSuccessToast(t("success"));
      form.reset();
      onOpenChange(false);
      onCreated?.(created.id);
    },
  });

  const { isSubmitting } = form.formState;

  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("title")}
      description={t("description")}
      footer={
        <Button
          type="submit"
          form={formId}
          className="w-full"
          disabled={isSubmitting}
        >
          {t("submit")}
        </Button>
      }
    >
      <ApiForm
        id={formId}
        onSubmit={onSubmit}
        formError={formError}
        alertRef={alertRef}
        pending={isSubmitting}
      >
        {children(form)}
      </ApiForm>
    </Modal>
  );
}
