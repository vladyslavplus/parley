"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";

import type { CrmEntityNamespace } from "@/features/crm/types";
import { useSoftDeleteWithUndo } from "@/features/crm/hooks/use-soft-delete-with-undo";
import { useRouter } from "@/i18n/navigation";

interface Options {
  namespace: CrmEntityNamespace;
  deleteEntity: () => Promise<void>;
  restoreEntity: () => Promise<unknown>;
  listRoute: string;
  recordRoute: string;
}

// Record page delete: confirm dialog state, soft delete with undo, then
// navigate back to the list (or to the record again when undone).
export function useCrmRecordDelete({
  namespace,
  deleteEntity,
  restoreEntity,
  listRoute,
  recordRoute,
}: Options) {
  const t = useTranslations(namespace);
  const router = useRouter();
  const [confirmOpen, setConfirmOpen] = useState(false);

  const { handleDelete } = useSoftDeleteWithUndo({
    deleteEntity,
    restoreEntity,
    deletedMessage: t("record.deleted"),
    onDeleted: () => {
      setConfirmOpen(false);
      router.push(listRoute);
    },
    onRestored: () => {
      router.push(recordRoute);
    },
  });

  return { confirmOpen, setConfirmOpen, handleDelete };
}
