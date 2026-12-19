"use client";

import { Layers, Tags, Trash2, UserPlus } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { Modal } from "@/components/ui/modal";
import { PERMISSIONS, type Permission } from "@/constants/permissions";
import { BulkAddToSegmentDialog } from "@/features/crm/components/bulk-add-to-segment-dialog";
import { BulkTagContactsDialog } from "@/features/crm/components/bulk-tag-contacts-dialog";
import { OwnerPicker } from "@/features/crm/components/owner-picker";
import { BULK_TAG_MODES, type BulkTagMode } from "@/features/crm/types";
import { Can } from "@/features/session/components/can";
import { describeError, toApiError } from "@/lib/errors";
import { showInfoToast, showSuccessToast } from "@/lib/toasts";

interface Props {
  selectedCount: number;
  writePermission: Permission;
  deletePermission: Permission;
  onAssignOwner: (ownerUserId: string) => Promise<void>;
  onDelete: () => Promise<void>;
  clearSelection: () => void;
  onTagContacts?: (mode: BulkTagMode, tagIds: string[]) => Promise<void>;
  onAddToSegment?: (
    segmentId: string,
    segmentName: string,
    idempotencyKey: string,
  ) => Promise<number>;
}

export function CrmBulkBar({
  selectedCount,
  writePermission,
  deletePermission,
  onAssignOwner,
  onDelete,
  clearSelection,
  onTagContacts,
  onAddToSegment,
}: Props) {
  const t = useTranslations("crm.bulk");
  const tErrors = useTranslations("errors.kinds");

  const [assignOpen, setAssignOpen] = useState(false);
  const [tagsOpen, setTagsOpen] = useState(false);
  const [segmentOpen, setSegmentOpen] = useState(false);
  const [deleteConfirmOpen, setDeleteConfirmOpen] = useState(false);
  const [selectedOwner, setSelectedOwner] = useState("");
  const [isPending, setIsPending] = useState(false);
  const [assignError, setAssignError] = useState<string | null>(null);

  async function handleAssign() {
    if (!selectedOwner) return;
    setIsPending(true);
    setAssignError(null);
    try {
      await onAssignOwner(selectedOwner);
      setAssignOpen(false);
      setSelectedOwner("");
      clearSelection();
    } catch (err) {
      const apiErr = toApiError(err);
      setAssignError(describeError(apiErr, (k) => tErrors(k)));
      // Keep selection on failure
    } finally {
      setIsPending(false);
    }
  }

  async function handleDelete() {
    setIsPending(true);
    try {
      await onDelete();
      setDeleteConfirmOpen(false);
      clearSelection();
    } finally {
      setIsPending(false);
    }
  }

  async function handleTagContacts(mode: BulkTagMode, tagIds: string[]) {
    if (!onTagContacts) return;
    await onTagContacts(mode, tagIds);
    showSuccessToast(
      t(mode === BULK_TAG_MODES.remove ? "tagsRemoved" : "tagsAdded", {
        count: selectedCount,
      }),
    );
    setTagsOpen(false);
    clearSelection();
  }

  async function handleAddToSegment(
    segmentId: string,
    segmentName: string,
    idempotencyKey: string,
  ) {
    if (!onAddToSegment) return;
    const added = await onAddToSegment(segmentId, segmentName, idempotencyKey);
    if (added === 0) {
      showInfoToast(t("segmentAllAlreadyMembers", { segment: segmentName }));
    } else {
      showSuccessToast(t("addedToSegment", { added, segment: segmentName }));
    }
    setSegmentOpen(false);
    clearSelection();
  }

  return (
    <div className="flex items-center gap-2">
      {/* Assign Owner button */}
      <Can permission={writePermission}>
        <Button
          variant="secondary"
          onClick={() => {
            setAssignError(null);
            setSelectedOwner("");
            setAssignOpen(true);
          }}
          className="gap-1.5 text-xs px-2.5"
        >
          <UserPlus className="h-3.5 w-3.5" />
          <span>{t("assignOwner")}</span>
        </Button>
      </Can>

      {onTagContacts ? (
        <Can permission={PERMISSIONS.contactsWrite}>
          <Button
            variant="secondary"
            onClick={() => setTagsOpen(true)}
            className="gap-1.5 text-xs px-2.5"
          >
            <Tags className="h-3.5 w-3.5" />
            <span>{t("tags")}</span>
          </Button>
        </Can>
      ) : null}

      {onAddToSegment ? (
        <Can permission={PERMISSIONS.campaignsManage}>
          <Button
            variant="secondary"
            onClick={() => setSegmentOpen(true)}
            className="gap-1.5 text-xs px-2.5"
          >
            <Layers className="h-3.5 w-3.5" />
            <span>{t("addToSegment")}</span>
          </Button>
        </Can>
      ) : null}

      {/* Delete button (Strictly permission-gated: sales reps won't see it!) */}
      <Can permission={deletePermission}>
        <Button
          variant="secondary"
          onClick={() => setDeleteConfirmOpen(true)}
          className="gap-1.5 text-xs px-2.5 text-destructive hover:bg-destructive/10"
        >
          <Trash2 className="h-3.5 w-3.5" />
          <span>{t("delete")}</span>
        </Button>
      </Can>

      {/* Assign Owner Dialog with shared OwnerPicker */}
      <Modal
        open={assignOpen}
        onOpenChange={(nextOpen) => {
          setAssignOpen(nextOpen);
          if (!nextOpen) {
            setAssignError(null);
            setSelectedOwner("");
          }
        }}
        size="sm"
        title={t("assignOwnerDialogTitle")}
        footer={
          <Button
            variant="primary"
            onClick={handleAssign}
            disabled={!selectedOwner || isPending}
            className="w-full"
          >
            {t("assign")}
          </Button>
        }
      >
        <div className="space-y-4">
          {assignError && <Alert tone="error">{assignError}</Alert>}

          <OwnerPicker
            variant="control"
            allowClear={false}
            value={selectedOwner || null}
            placeholder={t("selectOwner")}
            ariaLabel={t("selectOwner")}
            onChange={(nextOwnerId) => setSelectedOwner(nextOwnerId ?? "")}
          />
        </div>
      </Modal>

      {onTagContacts ? (
        <BulkTagContactsDialog
          open={tagsOpen}
          onOpenChange={setTagsOpen}
          selectedCount={selectedCount}
          onSubmit={handleTagContacts}
        />
      ) : null}

      {onAddToSegment ? (
        <BulkAddToSegmentDialog
          open={segmentOpen}
          onOpenChange={setSegmentOpen}
          selectedCount={selectedCount}
          onSubmit={handleAddToSegment}
        />
      ) : null}

      {/* Delete Confirmation Dialog */}
      <ConfirmDialog
        open={deleteConfirmOpen}
        onOpenChange={setDeleteConfirmOpen}
        title={t("deleteConfirmTitle")}
        description={t("deleteConfirmDescription", { count: selectedCount })}
        confirmLabel={t("delete")}
        onConfirm={handleDelete}
        destructive
      />
    </div>
  );
}
