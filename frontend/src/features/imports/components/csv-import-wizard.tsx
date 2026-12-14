"use client";

import { ArrowLeft } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";

import { buttonVariants } from "@/components/ui/button";
import { Stepper } from "@/components/ui/stepper";
import { LIMITS } from "@/constants/limits";
import { ROUTES } from "@/constants/routes";
import { isMappingComplete } from "@/features/imports/constants";
import { MappingStep } from "@/features/imports/components/mapping-step";
import { PreviewStep } from "@/features/imports/components/preview-step";
import { ReportStep } from "@/features/imports/components/report-step";
import { RunStep } from "@/features/imports/components/run-step";
import { UploadStep } from "@/features/imports/components/upload-step";
import { useCrmImport } from "@/features/imports/hooks/use-crm-import";
import {
  autoMapColumns,
  detectDelimiter,
  parseCsvTable,
  type ParsedCsv,
} from "@/features/imports/lib/parse-csv";
import type {
  CrmImportColumnMapping,
  CrmImportDelimiter,
  CrmImportDuplicateMode,
  CrmImportKind,
  CrmImportPayload,
} from "@/features/imports/types";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import { Link } from "@/i18n/navigation";

interface CsvImportWizardProps {
  kind: CrmImportKind;
}

const STEP_IDS = ["upload", "mapping", "preview", "run", "report"] as const;

function readFileText(file: File): Promise<string> {
  if (typeof file.text === "function") return file.text();
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result ?? ""));
    reader.onerror = () =>
      reject(reader.error ?? new Error("Unable to read file."));
    reader.readAsText(file);
  });
}

export function CsvImportWizard({ kind }: CsvImportWizardProps) {
  const t = useTranslations("crm.import");
  const customFieldsQuery = useCustomFields("contact", kind === "contacts");
  const customFields = (customFieldsQuery.data ?? []).filter(
    (field) => !field.archivedAt,
  );
  const {
    preview,
    previewPending,
    previewError,
    previewImport,
    startImport,
    retry,
    runState,
    resetImport,
  } = useCrmImport(kind);

  const [stepIndex, setStepIndex] = useState(0);
  const [csvText, setCsvText] = useState("");
  const [fileName, setFileName] = useState<string | null>(null);
  const [fileSizeBytes, setFileSizeBytes] = useState<number | null>(null);
  const [delimiter, setDelimiter] = useState<CrmImportDelimiter>(",");
  const [parsed, setParsed] = useState<ParsedCsv | null>(null);
  const [mapping, setMapping] = useState<CrmImportColumnMapping>({});
  const [duplicateMode, setDuplicateMode] =
    useState<CrmImportDuplicateMode>("skip");
  const [uploadError, setUploadError] = useState<string | null>(null);

  const mappingComplete = parsed ? isMappingComplete(kind, mapping) : false;
  const previewReady = Boolean(preview && Number(preview.validRows) > 0);
  const runCompleted = runState.phase === "completed";
  const canUploadAdvance =
    parsed !== null && uploadError === null && csvText.trim().length > 0;
  const maxStepIndex = runCompleted
    ? 4
    : previewReady
      ? 3
      : mappingComplete
        ? 2
        : canUploadAdvance
          ? 1
          : 0;

  const displayedStepIndex = runCompleted ? 4 : stepIndex;

  let canAdvance = false;
  if (displayedStepIndex === 0) canAdvance = canUploadAdvance;
  else if (displayedStepIndex === 1) canAdvance = mappingComplete;
  else if (displayedStepIndex === 2) {
    canAdvance = previewReady && !previewPending;
  }

  const isRunLocked =
    runState.phase === "starting" ||
    runState.phase === "queued" ||
    runState.phase === "running" ||
    runState.phase === "pollFailed";

  function clearFileState() {
    setCsvText("");
    setFileName(null);
    setFileSizeBytes(null);
    setParsed(null);
    setMapping({});
    resetImport();
  }

  function autoMappingFor(headers: readonly string[]): CrmImportColumnMapping {
    return autoMapColumns(
      headers,
      kind,
      kind === "contacts" ? customFields : [],
    );
  }

  async function handleFileSelected(file: File) {
    if (file.size > LIMITS.importMaxCsvBytes) {
      setUploadError(
        t("upload.errors.tooLarge", {
          maxMb: LIMITS.importMaxCsvBytes / (1024 * 1024),
        }),
      );
      clearFileState();
      setStepIndex(0);
      return;
    }

    let text: string;
    try {
      text = await readFileText(file);
    } catch {
      setUploadError(t("upload.errors.readFailed"));
      clearFileState();
      setStepIndex(0);
      return;
    }

    if (text.trim().length === 0) {
      setUploadError(t("upload.errors.empty"));
      clearFileState();
      setStepIndex(0);
      return;
    }

    const detected = detectDelimiter(text);
    const table = parseCsvTable(text, detected);
    if (table.headers.length === 0) {
      setUploadError(t("upload.errors.empty"));
      clearFileState();
      setStepIndex(0);
      return;
    }
    if (table.rowCount > LIMITS.importMaxRows) {
      setUploadError(
        t("upload.errors.tooManyRows", { max: LIMITS.importMaxRows }),
      );
      clearFileState();
      setStepIndex(0);
      return;
    }

    setCsvText(text);
    setFileName(file.name);
    setFileSizeBytes(file.size);
    setDelimiter(detected);
    setParsed(table);
    setMapping(autoMappingFor(table.headers));
    setUploadError(null);
    resetImport();
    setStepIndex(0);
  }

  function handleDelimiterChange(nextDelimiter: CrmImportDelimiter) {
    setDelimiter(nextDelimiter);
    if (!csvText) return;
    const table = parseCsvTable(csvText, nextDelimiter);
    setParsed(table);
    setMapping(autoMappingFor(table.headers));
    setUploadError(
      table.headers.length === 0 ? t("upload.errors.empty") : null,
    );
    resetImport();
  }

  function handleMappingChange(fieldKey: string, header: string) {
    setMapping((current) => {
      const next = { ...current };
      if (header) next[fieldKey] = header;
      else delete next[fieldKey];
      return next;
    });
    resetImport();
  }

  function handleDuplicateModeChange(mode: CrmImportDuplicateMode) {
    setDuplicateMode(mode);
    resetImport();
  }

  function buildPayload(): CrmImportPayload {
    return {
      csvText,
      delimiter,
      columnMapping: mapping,
      duplicateMode: kind === "contacts" ? duplicateMode : "skip",
    };
  }

  function runPreview() {
    if (!parsed) return;
    void previewImport(buildPayload());
  }

  function startRun() {
    if (!parsed) return;
    void startImport(buildPayload());
  }

  function retryRun() {
    if (!parsed) return;
    void retry(buildPayload());
  }

  function goToStep(nextIndex: number) {
    if (runCompleted || isRunLocked) return;
    const clamped = Math.min(nextIndex, maxStepIndex);
    if (clamped === displayedStepIndex) return;
    if (clamped === 2 && !preview && !previewPending && previewError === null) {
      runPreview();
    }
    if (clamped === 3 && runState.phase === "idle") {
      startRun();
    }
    setStepIndex(clamped);
  }

  function resetWizard() {
    resetImport();
    setStepIndex(0);
    setCsvText("");
    setFileName(null);
    setFileSizeBytes(null);
    setDelimiter(",");
    setParsed(null);
    setMapping({});
    setDuplicateMode("skip");
    setUploadError(null);
  }

  const steps = STEP_IDS.map((id) => ({
    id,
    title: t(`steps.${id}`),
  }));

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-bold tracking-tight text-foreground">
            {t(`kind.${kind}.title`)}
          </h1>
          <p className="mt-0.5 text-xs text-muted-foreground">
            {t(`kind.${kind}.subtitle`)}
          </p>
        </div>
        <Link
          href={kind === "contacts" ? ROUTES.contacts : ROUTES.orders}
          className={buttonVariants({
            variant: "secondary",
            className: "gap-1.5 px-3 text-xs",
          })}
        >
          <ArrowLeft className="h-4 w-4" aria-hidden="true" />
          <span>{t(`kind.${kind}.back`)}</span>
        </Link>
      </div>

      <Stepper
        steps={steps}
        currentStepIndex={displayedStepIndex}
        onStepChange={goToStep}
        autosaveStatus={null}
        canAdvance={canAdvance}
        isSubmitting={isRunLocked}
        maxStepIndex={maxStepIndex}
        finishLabel={null}
      >
        {displayedStepIndex === 0 ? (
          <UploadStep
            kind={kind}
            fileName={fileName}
            fileSizeBytes={fileSizeBytes}
            parsed={parsed}
            delimiter={delimiter}
            uploadError={uploadError}
            onFileSelected={(file) => void handleFileSelected(file)}
            onDelimiterChange={handleDelimiterChange}
          />
        ) : null}

        {displayedStepIndex === 1 && parsed ? (
          <MappingStep
            kind={kind}
            headers={parsed.headers}
            sampleRow={parsed.sampleRows[0] ?? null}
            customFields={
              kind === "contacts"
                ? customFields.map((field) => ({
                    key: field.key,
                    label: field.label,
                  }))
                : []
            }
            mapping={mapping}
            duplicateMode={duplicateMode}
            onMappingChange={handleMappingChange}
            onDuplicateModeChange={handleDuplicateModeChange}
          />
        ) : null}

        {displayedStepIndex === 2 ? (
          <PreviewStep
            preview={preview ?? null}
            pending={previewPending}
            errorMessage={previewError}
            onRetry={runPreview}
          />
        ) : null}

        {displayedStepIndex === 3 ? (
          <RunStep
            phase={runState.phase}
            job={runState.job}
            errorMessage={runState.errorMessage}
            totalRowsFallback={preview ? Number(preview.totalRows) : 0}
            onRetry={retryRun}
          />
        ) : null}

        {displayedStepIndex === 4 ? (
          <ReportStep
            kind={kind}
            job={runState.job}
            errors={preview?.errors ?? []}
            onReset={resetWizard}
          />
        ) : null}
      </Stepper>
    </div>
  );
}
