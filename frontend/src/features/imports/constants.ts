import type {
  CrmImportDelimiter,
  CrmImportDuplicateMode,
  CrmImportKind,
} from "./types";

export const CUSTOM_FIELD_PREFIX = "custom_field:";

export function customFieldTarget(key: string): string {
  return `${CUSTOM_FIELD_PREFIX}${key}`;
}

export type ImportFieldLabelKey =
  | "firstName"
  | "lastName"
  | "email"
  | "phone"
  | "jobTitle"
  | "country"
  | "city"
  | "externalRef"
  | "orderedAt"
  | "totalAmount"
  | "lineCount"
  | "isCancellation"
  | "contactExternalRef"
  | "contactEmail";

export interface ImportTargetFieldDefinition {
  key: string;
  labelKey: ImportFieldLabelKey;
  required?: boolean;
}

export const CONTACT_TARGET_FIELDS: readonly ImportTargetFieldDefinition[] = [
  { key: "first_name", labelKey: "firstName", required: true },
  { key: "last_name", labelKey: "lastName" },
  { key: "email", labelKey: "email" },
  { key: "phone", labelKey: "phone" },
  { key: "job_title", labelKey: "jobTitle" },
  { key: "country", labelKey: "country" },
  { key: "city", labelKey: "city" },
  { key: "external_ref", labelKey: "externalRef" },
];

export const ORDER_TARGET_FIELDS: readonly ImportTargetFieldDefinition[] = [
  { key: "external_ref", labelKey: "externalRef", required: true },
  { key: "ordered_at", labelKey: "orderedAt", required: true },
  { key: "total_amount", labelKey: "totalAmount", required: true },
  { key: "contact_external_ref", labelKey: "contactExternalRef" },
  { key: "contact_email", labelKey: "contactEmail" },
  { key: "line_count", labelKey: "lineCount" },
  { key: "is_cancellation", labelKey: "isCancellation" },
];

export const ORDER_CONTACT_FIELDS = [
  "contact_external_ref",
  "contact_email",
] as const;

export const IMPORT_DELIMITERS = [
  { value: ",", labelKey: "comma" },
  { value: ";", labelKey: "semicolon" },
  { value: "\t", labelKey: "tab" },
] as const satisfies readonly {
  value: CrmImportDelimiter;
  labelKey: string;
}[];

export type ImportDelimiterLabelKey =
  (typeof IMPORT_DELIMITERS)[number]["labelKey"];

export const IMPORT_DUPLICATE_MODES: readonly CrmImportDuplicateMode[] = [
  "skip",
  "update",
];

const CONTACT_HEADER_ALIASES: Record<string, readonly string[]> = {
  first_name: [
    "first_name",
    "first name",
    "firstname",
    "first",
    "given name",
    "name",
    "ім'я",
    "имя",
  ],
  last_name: [
    "last_name",
    "last name",
    "lastname",
    "last",
    "surname",
    "family name",
    "прізвище",
    "фамилия",
  ],
  email: [
    "email",
    "e-mail",
    "email address",
    "e-mail address",
    "mail",
    "пошта",
    "електронна пошта",
    "email адреса",
  ],
  phone: [
    "phone",
    "phone number",
    "mobile",
    "telephone",
    "tel",
    "телефон",
    "мобільний",
  ],
  job_title: [
    "job_title",
    "job title",
    "title",
    "position",
    "role",
    "посада",
    "должность",
  ],
  country: ["country", "country code", "країна", "страна"],
  city: ["city", "town", "місто", "город"],
  external_ref: [
    "external_ref",
    "external ref",
    "external id",
    "externalid",
    "contact id",
    "customer_id",
    "customer id",
    "crm id",
    "ref",
    "reference",
    "ідентифікатор",
    "зовнішній ідентифікатор",
  ],
};

const ORDER_HEADER_ALIASES: Record<string, readonly string[]> = {
  external_ref: [
    "external_ref",
    "external ref",
    "external id",
    "externalid",
    "order_id",
    "order id",
    "order number",
    "invoice",
    "invoice number",
    "invoice_id",
    "invoice id",
    "number",
    "id замовлення",
    "номер замовлення",
    "рахунок",
    "номер рахунку",
  ],
  ordered_at: [
    "ordered_at",
    "ordered at",
    "order_date",
    "order date",
    "ordered date",
    "date",
    "created_at",
    "created at",
    "timestamp",
    "order time",
    "дата",
    "дата замовлення",
  ],
  total_amount: [
    "total_amount",
    "total amount",
    "amount",
    "total",
    "sum",
    "price",
    "order total",
    "сума",
    "загальна сума",
    "вартість",
  ],
  line_count: [
    "line_count",
    "line count",
    "lines",
    "quantity",
    "qty",
    "items",
    "item count",
    "кількість",
    "кількість позицій",
  ],
  is_cancellation: [
    "is_cancellation",
    "is cancellation",
    "cancellation",
    "cancelled",
    "canceled",
    "is_cancelled",
    "is_canceled",
    "скасування",
    "чи скасовано",
  ],
  contact_external_ref: [
    "contact_external_ref",
    "contact external ref",
    "contact_id",
    "contact id",
    "contact identifier",
    "customer_id",
    "customer id",
    "id контакту",
    "ідентифікатор контакту",
  ],
  contact_email: [
    "contact_email",
    "contact email",
    "customer_email",
    "customer email",
    "email",
    "e-mail",
    "email контакту",
    "пошта клієнта",
    "email клієнта",
  ],
};

export function headerAliasesFor(
  kind: CrmImportKind,
): Record<string, readonly string[]> {
  return kind === "contacts" ? CONTACT_HEADER_ALIASES : ORDER_HEADER_ALIASES;
}

// Case- and punctuation-insensitive form shared by header auto-mapping.
export function normalizeHeader(value: string): string {
  return value
    .trim()
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, "");
}

export function targetFieldsFor(
  kind: CrmImportKind,
): readonly ImportTargetFieldDefinition[] {
  return kind === "orders" ? ORDER_TARGET_FIELDS : CONTACT_TARGET_FIELDS;
}

export function isMappingComplete(
  kind: CrmImportKind,
  mapping: Record<string, string>,
): boolean {
  if (kind === "contacts") {
    return Boolean(mapping.first_name);
  }
  if (!mapping.external_ref || !mapping.ordered_at || !mapping.total_amount) {
    return false;
  }
  return ORDER_CONTACT_FIELDS.some((field) => Boolean(mapping[field]));
}
