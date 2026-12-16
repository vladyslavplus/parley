import type { Schemas } from "@/lib/api/schemas";

export type Contact = Schemas["ContactView"];
export type Company = Schemas["CompanyView"];
export type Tag = Schemas["TagView"];
export type CrmEntityNamespace = "crm.contacts" | "crm.companies";

export type CustomFieldDefinition = Schemas["CustomFieldDefinitionView"];

export type ContactPage = Schemas["KeysetCursorPageOfContactView"];
export type CompanyPage = Schemas["KeysetCursorPageOfCompanyView"];

export interface ContactFilters {
  q?: string;
  tagId?: string;
  companyId?: string;
  ownerUserId?: string;
  // RFM segment code (`SEGMENT_CODES`); empty means no segment filter.
  segment?: string;
  // CLV segment code (`CLV_SEGMENT_CODES`); empty means no segment filter.
  clvSegment?: string;
  createdFrom?: string;
  createdTo?: string;
  sort?: string;
  order?: "asc" | "desc";
  after?: string | null;
  limit?: number;
}

export interface CompanyFilters {
  q?: string;
  ownerUserId?: string;
  sort?: string;
  order?: "asc" | "desc";
  after?: string | null;
  limit?: number;
}
