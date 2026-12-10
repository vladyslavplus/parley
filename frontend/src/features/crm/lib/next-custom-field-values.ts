import type { CustomFieldDefinition } from "@/features/crm/types";

// The API rejects archived keys, so the payload carries active definitions
// only. The edited key takes the new value, every other key keeps its value.
export function nextCustomFieldValues(
  definitions: CustomFieldDefinition[],
  current: Record<string, unknown> | null | undefined,
  key: string,
  value: unknown,
): Record<string, unknown> {
  const existing = current ?? {};
  const next: Record<string, unknown> = {};
  for (const def of definitions) {
    if (def.archivedAt) continue;
    next[def.key] = def.key === key ? value : (existing[def.key] ?? null);
  }
  return next;
}
