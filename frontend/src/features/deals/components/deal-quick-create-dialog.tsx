"use client";

import { useTranslations } from "next-intl";
import { useState } from "react";

import { ApiForm } from "@/components/forms/api-form";
import { FormField } from "@/components/forms/form-field";
import { useApiForm } from "@/components/forms/use-api-form";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Modal } from "@/components/ui/modal";
import { LIMITS } from "@/constants/limits";
import { CompanyPicker } from "@/features/crm/components/company-picker";
import { OwnerPicker } from "@/features/crm/components/owner-picker";
import { ContactPicker } from "@/features/deals/components/contact-picker";
import { useDealMutations } from "@/features/deals/hooks/use-deal-mutations";
import {
  createDealQuickSchema,
  type DealQuickValues,
} from "@/features/deals/schemas/deal-schema";
import { useMe } from "@/lib/api/hooks/use-api";
import { showSuccessToast } from "@/lib/toasts";

const DEAL_FORM_ID = "deal-quick-create-form";

// A record the new deal is linked to from the start, such as the contact
// whose Deals tab opened the dialog.
export interface DealLinkDefault {
  id: string;
  name: string | null;
}

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onCreated?: (dealId: string) => void;
  defaultStageId?: string;
  defaultCompany?: DealLinkDefault;
  defaultContact?: DealLinkDefault;
}

export function DealQuickCreateDialog({
  open,
  onOpenChange,
  onCreated,
  defaultStageId,
  defaultCompany,
  defaultContact,
}: Props) {
  const t = useTranslations("crm.deals.quickCreate");
  const tValidation = useTranslations("validation");
  const { data: me } = useMe();
  const { createDeal } = useDealMutations();

  const organizationCurrency =
    me?.organization?.currency ?? LIMITS.defaultCurrency;

  const [selectedCompany, setSelectedCompany] =
    useState<DealLinkDefault | null>(defaultCompany ?? null);
  const [selectedContact, setSelectedContact] =
    useState<DealLinkDefault | null>(defaultContact ?? null);
  const [selectedOwnerId, setSelectedOwnerId] = useState<string>("");

  const schema = createDealQuickSchema((k, v) => tValidation(k, v));

  const { form, onSubmit, formError, alertRef } = useApiForm<DealQuickValues>({
    schema,
    defaultValues: {
      title: "",
      amount: "0",
      currency: organizationCurrency,
      companyId: defaultCompany?.id ?? "",
      contactId: defaultContact?.id ?? "",
      ownerUserId: me?.user.id ?? "",
      stageId: defaultStageId ?? "",
    },
    fields: [
      "title",
      "amount",
      "currency",
      "companyId",
      "contactId",
      "ownerUserId",
    ],
    submit: async (values) => {
      const created = await createDeal({
        title: values.title,
        amount: parseFloat(String(values.amount || "0")),
        currency: organizationCurrency,
        companyId: selectedCompany?.id ?? null,
        contactId: selectedContact?.id ?? null,
        ownerUserId: selectedOwnerId || me?.user.id || null,
        stageId: defaultStageId || null,
      });

      showSuccessToast(t("created"));
      form.reset();
      setSelectedCompany(defaultCompany ?? null);
      setSelectedContact(defaultContact ?? null);
      setSelectedOwnerId("");
      onOpenChange(false);
      onCreated?.(created.id);
    },
  });

  const {
    register,
    formState: { errors, isSubmitting },
  } = form;

  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("title")}
      description={t("description")}
      size="lg"
      footer={
        <Button
          type="submit"
          form={DEAL_FORM_ID}
          className="w-full"
          disabled={isSubmitting}
        >
          {t("submit")}
        </Button>
      }
    >
      <ApiForm
        id={DEAL_FORM_ID}
        onSubmit={onSubmit}
        formError={formError}
        alertRef={alertRef}
        pending={isSubmitting}
      >
        <FormField label={t("name")} error={errors.title?.message} required>
          <Input
            {...register("title")}
            placeholder={t("namePlaceholder")}
            maxLength={LIMITS.dealTitleMaxLength}
            autoFocus
          />
        </FormField>

        <div className="grid grid-cols-2 gap-3">
          <FormField
            label={t("amount")}
            error={errors.amount?.message}
            required
          >
            <Input
              type="number"
              step="any"
              min="0"
              {...register("amount")}
              placeholder="0.00"
            />
          </FormField>

          <FormField label={t("currency")}>
            <Input
              value={organizationCurrency}
              disabled
              className="bg-muted text-muted-foreground cursor-not-allowed"
            />
          </FormField>
        </div>

        <FormField label={t("company")}>
          <CompanyPicker
            value={selectedCompany?.id ?? null}
            valueName={selectedCompany?.name}
            onChange={(id, name) => {
              setSelectedCompany(id ? { id, name: name ?? null } : null);
              form.setValue("companyId", id ?? "", { shouldDirty: true });
            }}
            placeholder={t("selectCompany")}
          />
        </FormField>

        <FormField label={t("contact")}>
          <ContactPicker
            value={selectedContact?.id ?? null}
            valueName={selectedContact?.name}
            companyId={selectedCompany?.id ?? null}
            onChange={(id, name) => {
              setSelectedContact(id ? { id, name: name ?? null } : null);
              form.setValue("contactId", id ?? "", { shouldDirty: true });
            }}
            placeholder={t("selectContact")}
          />
        </FormField>

        <FormField label={t("owner")}>
          <OwnerPicker
            value={selectedOwnerId || me?.user.id || null}
            onChange={(id) => {
              setSelectedOwnerId(id ?? "");
              form.setValue("ownerUserId", id ?? "", { shouldDirty: true });
            }}
            placeholder={t("selectOwner")}
          />
        </FormField>
      </ApiForm>
    </Modal>
  );
}
