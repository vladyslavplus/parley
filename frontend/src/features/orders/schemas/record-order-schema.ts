import { z } from "zod";
import { LIMITS } from "@/constants/limits";
import type { ValidationT } from "@/lib/validation/fields";
import { localDateTimeStringToUtcIso } from "@/lib/time-zones";

// Client rules mirror RecordOrderCommandValidator for UX only; the server
// stays the source of truth.
const AMOUNT_PATTERN = /^\d+(\.\d{1,2})?$/;
const WHOLE_NUMBER_PATTERN = /^\d+$/;

export const createRecordOrderSchema = (t: ValidationT, timeZone: string) =>
  z.object({
    contactId: z.string().min(1, t("required")),
    orderedAt: z
      .string()
      .min(1, t("required"))
      .refine((value) => {
        const iso = localDateTimeStringToUtcIso(value, timeZone);
        return iso !== null && Date.parse(iso) <= Date.now();
      }, t("orderedInFuture")),
    totalAmount: z
      .string()
      .trim()
      .min(1, t("required"))
      .refine(
        (value) =>
          AMOUNT_PATTERN.test(value) &&
          Number(value) > 0 &&
          Number(value) <= LIMITS.orderTotalMax,
        t("orderAmount"),
      ),
    lineCount: z
      .string()
      .trim()
      .min(1, t("required"))
      .refine(
        (value) =>
          WHOLE_NUMBER_PATTERN.test(value) &&
          Number(value) >= LIMITS.orderLineCountMin &&
          Number(value) <= LIMITS.orderLineCountMax,
        t("wholeNumberRange", {
          min: LIMITS.orderLineCountMin,
          max: LIMITS.orderLineCountMax,
        }),
      ),
    externalRef: z
      .string()
      .trim()
      .max(
        LIMITS.orderExternalRefMaxLength,
        t("tooLong", { max: LIMITS.orderExternalRefMaxLength }),
      ),
  });

export type RecordOrderValues = z.infer<
  ReturnType<typeof createRecordOrderSchema>
>;
