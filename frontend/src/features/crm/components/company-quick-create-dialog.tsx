"use client";

import { useTranslations } from "next-intl";

import { FormField } from "@/components/forms/form-field";
import { Input } from "@/components/ui/input";
import { CrmQuickCreateDialog } from "@/features/crm/components/crm-quick-create-dialog";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { createCompanyQuickSchema } from "@/features/crm/schemas/company-schema";

const COMPANY_FORM_ID = "company-quick-create-form";

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onCreated?: (companyId: string) => void;
}

export function CompanyQuickCreateDialog({
  open,
  onOpenChange,
  onCreated,
}: Props) {
  const t = useTranslations("crm.companies.quickCreate");
  const { createCompany } = useCrmMutations();

  return (
    <CrmQuickCreateDialog
      namespace="crm.companies.quickCreate"
      formId={COMPANY_FORM_ID}
      open={open}
      onOpenChange={onOpenChange}
      onCreated={onCreated}
      schema={createCompanyQuickSchema}
      defaultValues={{
        name: "",
        domain: "",
        country: "",
        industry: "",
      }}
      create={(values, ownerUserId) =>
        createCompany({
          name: values.name,
          domain: values.domain || null,
          country: values.country ? values.country.toUpperCase() : null,
          industry: values.industry || null,
          ownerUserId,
        })
      }
    >
      {(form) => {
        const { errors } = form.formState;
        return (
          <>
            {/* Field 1: Name (required) */}
            <FormField label={t("name")} error={errors.name?.message} required>
              <Input
                autoFocus
                {...form.register("name")}
                className="bg-background"
              />
            </FormField>

            {/* Field 2: Domain */}
            <FormField label={t("domain")} error={errors.domain?.message}>
              <Input
                placeholder={t("domainPlaceholder")}
                {...form.register("domain")}
                className="bg-background"
              />
            </FormField>

            {/* Field 3: Country */}
            <FormField label={t("country")} error={errors.country?.message}>
              <Input
                placeholder={t("countryPlaceholder")}
                maxLength={2}
                {...form.register("country")}
                className="bg-background"
              />
            </FormField>

            {/* Field 4: Industry */}
            <FormField label={t("industry")} error={errors.industry?.message}>
              <Input {...form.register("industry")} className="bg-background" />
            </FormField>
          </>
        );
      }}
    </CrmQuickCreateDialog>
  );
}
