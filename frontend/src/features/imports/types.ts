import type { Schemas } from "@/lib/api/schemas";

export type CrmImportKind = Schemas["CrmImportPreviewView"]["kind"];
export type CrmImportDuplicateMode = Schemas["CrmImportView"]["duplicateMode"];
export type CrmImportStatus = Schemas["CrmImportView"]["status"];
export type CrmImportPreview = Schemas["CrmImportPreviewView"];
export type CrmImportSampleRow = Schemas["CrmImportPreviewSampleRowView"];
export type CrmImportPreviewError = Schemas["CrmImportPreviewErrorView"];
export type CrmImportJob = Schemas["CrmImportView"];
export type CrmImportRequest = Schemas["CrmImportRequest"];
export type CrmImportAction = CrmImportSampleRow["action"];

export type CrmImportCustomField = Pick<
  Schemas["CustomFieldDefinitionView"],
  "key" | "label"
>;

export type CrmImportDelimiter = "," | ";" | "\t";

export type CrmImportColumnMapping = Record<string, string>;

export interface CrmImportPayload {
  csvText: string;
  delimiter: CrmImportDelimiter;
  columnMapping: CrmImportColumnMapping;
  duplicateMode: CrmImportDuplicateMode;
}

export type CrmImportRunPhase =
  "idle" | "starting" | CrmImportStatus | "pollFailed" | "expired";

export interface CrmImportRunState {
  phase: CrmImportRunPhase;
  job: CrmImportJob | null;
  errorMessage: string | null;
}
