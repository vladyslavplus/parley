"use client";

import { useTranslations } from "next-intl";

import { FormField } from "@/components/forms/form-field";
import { Input } from "@/components/ui/input";
import { ERROR_CODES } from "@/constants/error-codes";
import { CompanyPicker } from "@/features/crm/components/company-picker";
import { CrmQuickCreateDialog } from "@/features/crm/components/crm-quick-create-dialog";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { createContactQuickSchema } from "@/features/crm/schemas/contact-schema";

const CONTACT_FORM_ID = "contact-quick-create-form";

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onCreated?: (contactId: string) => void;
}

export function ContactQuickCreateDialog({
  open,
  onOpenChange,
  onCreated,
}: Props) {
  const t = useTranslations("crm.contacts.quickCreate");
  const { createContact } = useCrmMutations();

  return (
    <CrmQuickCreateDialog
      namespace="crm.contacts.quickCreate"
      formId={CONTACT_FORM_ID}
      open={open}
      onOpenChange={onOpenChange}
      onCreated={onCreated}
      schema={createContactQuickSchema}
      defaultValues={{
        firstName: "",
        lastName: "",
        email: "",
        phone: "",
        companyId: "",
      }}
      codeFields={{
        [ERROR_CODES.contactEmailTaken]: "email",
      }}
      create={(values, ownerUserId) =>
        createContact({
          firstName: values.firstName,
          lastName: values.lastName || null,
          email: values.email || null,
          phone: values.phone || null,
          companyId: values.companyId || null,
          ownerUserId,
        })
      }
    >
      {(form) => {
        const { errors } = form.formState;
        return (
          <>
            {/* Field 1: First name (required) */}
            <FormField
              label={t("firstName")}
              error={errors.firstName?.message}
              required
            >
              <Input
                autoFocus
                {...form.register("firstName")}
                className="bg-background"
              />
            </FormField>

            {/* Field 2: Last name */}
            <FormField label={t("lastName")} error={errors.lastName?.message}>
              <Input {...form.register("lastName")} className="bg-background" />
            </FormField>

            {/* Field 3: Email */}
            <FormField label={t("email")} error={errors.email?.message}>
              <Input
                type="email"
                {...form.register("email")}
                className="bg-background"
              />
            </FormField>

            {/* Field 4: Phone */}
            <FormField label={t("phone")} error={errors.phone?.message}>
              <Input
                type="tel"
                {...form.register("phone")}
                className="bg-background"
              />
            </FormField>

            {/* Field 5: Company */}
            <FormField label={t("company")} error={errors.companyId?.message}>
              <CompanyPicker
                value={form.watch("companyId")}
                placeholder={t("noCompany")}
                onChange={(selectedId) => {
                  form.setValue("companyId", selectedId ?? "", {
                    shouldValidate: true,
                    shouldDirty: true,
                  });
                }}
              />
            </FormField>
          </>
        );
      }}
    </CrmQuickCreateDialog>
  );
}
