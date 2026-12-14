"use client";

import { useTranslations } from "next-intl";
import { useState } from "react";
import { ApiForm } from "@/components/forms/api-form";
import { FormField } from "@/components/forms/form-field";
import { useApiForm } from "@/components/forms/use-api-form";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Modal, ModalFooter } from "@/components/ui/modal";
import { ERROR_CODES } from "@/constants/error-codes";
import { LIMITS } from "@/constants/limits";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { ContactPicker } from "@/features/crm/components/contact-picker";
import {
  useOrderMutations,
  type RecordOrderInput,
} from "@/features/orders/hooks/use-order-mutations";
import {
  createRecordOrderSchema,
  type RecordOrderValues,
} from "@/features/orders/schemas/record-order-schema";
import { isUnsettledWrite } from "@/features/orders/lib/unsettled-write";
import { useMe } from "@/lib/api/hooks/use-api";
import {
  displayTimeZone,
  localDateTimeStringToUtcIso,
  utcIsoToLocalDateTimeString,
} from "@/lib/time-zones";
import { showSuccessToast } from "@/lib/toasts";

const FORM_ID = "record-order-form";
const RECORD_ORDER_FIELDS = [
  "contactId",
  "orderedAt",
  "totalAmount",
  "lineCount",
  "externalRef",
] as const;

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  // The contact the order belongs to when the dialog opens from a contact
  // record. Without it the dialog asks for one.
  contactId?: string;
}

export function RecordOrderDialog({ open, onOpenChange, contactId }: Props) {
  const t = useTranslations("crm.orders.record");

  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("title")}
      description={t("description")}
      size="lg"
    >
      {/* Mounted only while open, so every opening starts from a clean form. */}
      <RecordOrderForm
        contactId={contactId}
        onDone={() => onOpenChange(false)}
      />
    </Modal>
  );
}

function RecordOrderForm({
  contactId,
  onDone,
}: {
  contactId?: string;
  onDone: () => void;
}) {
  const t = useTranslations("crm.orders.record");
  const tValidation = useTranslations("validation");
  const { data: me } = useMe();
  const { recordOrder } = useOrderMutations();
  const timeZone = displayTimeZone(me);
  const currency = me?.organization.currency ?? LIMITS.defaultCurrency;
  // One confirmation is one attempt: retries after a lost answer reuse its key.
  const [attempt] = useState(() => new AttemptKey());
  const [now] = useState(() => new Date());
  const [selectedContact, setSelectedContact] = useState<{
    id: string;
    name: string | null;
  } | null>(null);
  const nowLocal = utcIsoToLocalDateTimeString(now.toISOString(), timeZone);

  const schema = createRecordOrderSchema(
    (key, values) => tValidation(key, values),
    timeZone,
  );

  const { form, onSubmit, formError, alertRef } = useApiForm<RecordOrderValues>(
    {
      schema,
      defaultValues: {
        contactId: contactId ?? "",
        orderedAt: nowLocal,
        totalAmount: "",
        lineCount: String(LIMITS.orderLineCountDefault),
        externalRef: "",
      },
      fields: RECORD_ORDER_FIELDS,
      codeFields: {
        [ERROR_CODES.orderContactNotFound]: "contactId",
        [ERROR_CODES.orderExternalRefTaken]: "externalRef",
      },
      submit: async (values) => {
        const body: RecordOrderInput = {
          contactId: values.contactId,
          orderedAt: localDateTimeStringToUtcIso(values.orderedAt, timeZone),
          totalAmount: Number(values.totalAmount),
          lineCount: Number(values.lineCount),
          externalRef: values.externalRef || null,
        };
        try {
          // Editing the form after a failed try starts a new attempt: the
          // server rejects a changed body sent under the old key.
          await recordOrder(body, attempt.next(JSON.stringify(body)));
        } catch (caught) {
          if (!isUnsettledWrite(caught)) attempt.finish();
          throw caught;
        }
        attempt.finish();
        showSuccessToast(t("saved"));
        onDone();
      },
    },
  );

  const {
    register,
    setValue,
    formState: { errors, isDirty, isSubmitting },
  } = form;

  return (
    <>
      <ApiForm
        id={FORM_ID}
        onSubmit={onSubmit}
        formError={formError}
        alertRef={alertRef}
        pending={isSubmitting}
      >
        {contactId ? null : (
          <FormField
            label={t("fields.contact")}
            error={errors.contactId?.message}
            required
          >
            <ContactPicker
              value={selectedContact?.id ?? null}
              valueName={selectedContact?.name}
              onChange={(id, name) => {
                setSelectedContact(id ? { id, name: name ?? null } : null);
                setValue("contactId", id ?? "", {
                  shouldDirty: true,
                  shouldValidate: true,
                });
              }}
              placeholder={t("fields.contactPlaceholder")}
            />
          </FormField>
        )}
        <div className="grid grid-cols-2 gap-3">
          <FormField
            label={t("fields.orderedAt")}
            error={errors.orderedAt?.message}
            required
          >
            <Input
              type="datetime-local"
              max={nowLocal}
              {...register("orderedAt")}
            />
          </FormField>
          <FormField
            label={t("fields.lineCount")}
            error={errors.lineCount?.message}
            required
          >
            <Input
              type="number"
              inputMode="numeric"
              step={1}
              min={LIMITS.orderLineCountMin}
              max={LIMITS.orderLineCountMax}
              {...register("lineCount")}
            />
          </FormField>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <FormField
            label={t("fields.total")}
            error={errors.totalAmount?.message}
            required
          >
            <Input
              type="number"
              inputMode="decimal"
              step="0.01"
              min="0.01"
              placeholder="0.00"
              {...register("totalAmount")}
            />
          </FormField>
          <FormField label={t("fields.currency")}>
            <Input
              value={currency}
              disabled
              className="bg-muted text-muted-foreground cursor-not-allowed"
            />
          </FormField>
        </div>
        <FormField
          label={t("fields.invoice")}
          error={errors.externalRef?.message}
          hint={t("fields.invoiceHint")}
        >
          <Input
            maxLength={LIMITS.orderExternalRefMaxLength}
            className="font-mono text-xs"
            {...register("externalRef")}
          />
        </FormField>
      </ApiForm>
      <ModalFooter>
        <Button
          type="submit"
          form={FORM_ID}
          className="w-full"
          disabled={!isDirty || isSubmitting}
        >
          {t("submit")}
        </Button>
      </ModalFooter>
    </>
  );
}
