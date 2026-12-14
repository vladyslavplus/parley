import {
  customFieldTarget,
  headerAliasesFor,
  normalizeHeader,
  targetFieldsFor,
} from "@/features/imports/constants";
import type {
  CrmImportColumnMapping,
  CrmImportCustomField,
  CrmImportDelimiter,
  CrmImportKind,
} from "@/features/imports/types";

const UTF8_BOM = "\uFEFF";
const QUOTE = '"';
const SAMPLE_ROW_LIMIT = 5;
const DELIMITER_CANDIDATES: readonly CrmImportDelimiter[] = [",", ";", "\t"];

export interface ParsedCsv {
  headers: string[];
  sampleRows: string[][];
  rowCount: number;
  delimiter: CrmImportDelimiter;
  byteSize: number;
}

export function utf8ByteSize(text: string): number {
  return new TextEncoder().encode(text).length;
}

function stripBom(text: string): string {
  return text.startsWith(UTF8_BOM) ? text.slice(1) : text;
}

// Picks the delimiter that appears most often outside quotes on the first
// logical line, defaulting to a comma when the header has no delimiter.
export function detectDelimiter(csvText: string): CrmImportDelimiter {
  const text = stripBom(csvText);
  const counts: Record<CrmImportDelimiter, number> = {
    ",": 0,
    ";": 0,
    "\t": 0,
  };
  let inQuotes = false;

  for (let index = 0; index < text.length; index += 1) {
    const current = text[index];
    if (current === QUOTE) {
      if (inQuotes && text[index + 1] === QUOTE) {
        index += 1;
      } else {
        inQuotes = !inQuotes;
      }
      continue;
    }
    if (inQuotes) continue;
    if (current === "\r" || current === "\n") break;
    if (current === "," || current === ";" || current === "\t") {
      counts[current] += 1;
    }
  }

  let detected: CrmImportDelimiter = ",";
  let best = 0;
  for (const candidate of DELIMITER_CANDIDATES) {
    if (counts[candidate] > best) {
      best = counts[candidate];
      detected = candidate;
    }
  }
  return detected;
}

function parseRecords(text: string, delimiter: CrmImportDelimiter): string[][] {
  const records: string[][] = [];
  let index = 0;

  while (index < text.length) {
    const cells: string[] = [];
    let field = "";
    let inQuotes = false;
    let fieldStarted = false;
    let recordEnded = false;

    while (index < text.length && !recordEnded) {
      const current = text[index];

      if (inQuotes) {
        if (current === QUOTE) {
          if (text[index + 1] === QUOTE) {
            field += QUOTE;
            index += 2;
          } else {
            inQuotes = false;
            index += 1;
          }
        } else {
          field += current;
          index += 1;
        }
        continue;
      }

      if (current === QUOTE && field.length === 0 && !fieldStarted) {
        inQuotes = true;
        fieldStarted = true;
        index += 1;
      } else if (current === delimiter) {
        cells.push(field);
        field = "";
        fieldStarted = false;
        index += 1;
      } else if (current === "\r" || current === "\n") {
        index += current === "\r" && text[index + 1] === "\n" ? 2 : 1;
        recordEnded = true;
      } else {
        field += current;
        fieldStarted = true;
        index += 1;
      }
    }

    cells.push(field);
    records.push(cells);
  }

  return records;
}

function isBlankRecord(record: readonly string[]): boolean {
  return record.every((cell) => cell.trim().length === 0);
}

function trimmedCells(
  record: readonly string[],
  headerCount: number,
): string[] {
  const cells = record.map((cell) => cell.trim());
  while (cells.length < headerCount) cells.push("");
  return cells.slice(0, headerCount);
}

export function parseCsvTable(
  csvText: string,
  delimiter?: CrmImportDelimiter,
): ParsedCsv {
  const text = stripBom(csvText);
  const resolvedDelimiter = delimiter ?? detectDelimiter(text);
  const records = parseRecords(text, resolvedDelimiter);
  const headerIndex = records.findIndex((record) => !isBlankRecord(record));
  const byteSize = utf8ByteSize(csvText);

  if (headerIndex < 0) {
    return {
      headers: [],
      sampleRows: [],
      rowCount: 0,
      delimiter: resolvedDelimiter,
      byteSize,
    };
  }

  const headers = records[headerIndex].map((header) => header.trim());
  const dataRows = records
    .slice(headerIndex + 1)
    .filter((record) => !isBlankRecord(record));

  return {
    headers,
    sampleRows: dataRows
      .slice(0, SAMPLE_ROW_LIMIT)
      .map((row) => trimmedCells(row, headers.length)),
    rowCount: dataRows.length,
    delimiter: resolvedDelimiter,
    byteSize,
  };
}

export function autoMapColumns(
  headers: readonly string[],
  kind: CrmImportKind,
  customFields: readonly CrmImportCustomField[] = [],
): CrmImportColumnMapping {
  const mapping: CrmImportColumnMapping = {};
  const usedHeaders = new Set<string>();
  const normalizedHeaders = headers.map((header) => ({
    raw: header,
    normalized: normalizeHeader(header),
  }));
  const aliasesByField = headerAliasesFor(kind);

  function mapField(target: string, aliases: readonly string[]) {
    const candidates = new Set(aliases.map(normalizeHeader));
    candidates.add(normalizeHeader(target));
    for (const candidate of candidates) {
      if (!candidate) continue;
      const match = normalizedHeaders.find(
        (header) =>
          !usedHeaders.has(header.raw) && header.normalized === candidate,
      );
      if (match) {
        mapping[target] = match.raw;
        usedHeaders.add(match.raw);
        return;
      }
    }
  }

  for (const field of targetFieldsFor(kind)) {
    mapField(field.key, aliasesByField[field.key] ?? [field.key]);
  }

  if (kind === "contacts") {
    for (const field of customFields) {
      mapField(customFieldTarget(field.key), [
        customFieldTarget(field.key),
        field.key,
        field.label,
      ]);
    }
  }

  return mapping;
}
