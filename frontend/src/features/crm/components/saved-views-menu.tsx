"use client";

import * as Popover from "@radix-ui/react-popover";
import {
  Bookmark,
  BookmarkPlus,
  Check,
  Loader2,
  Pencil,
  RefreshCw,
  RotateCcw,
  Trash2,
} from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";

import { Alert } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { PERMISSIONS } from "@/constants/permissions";
import { SaveViewDialog } from "@/features/crm/components/save-view-dialog";
import {
  useSavedViewMutations,
  useSavedViews,
} from "@/features/crm/hooks/use-saved-views";
import type {
  SavedTableView,
  SavedTableViewState,
  SavedViewTableKey,
} from "@/features/crm/saved-views/saved-view-state";
import { useCan } from "@/features/session/components/can";
import { describeError, toApiError } from "@/lib/errors";
import { showSuccessToast } from "@/lib/toasts";
import { cn } from "@/lib/utils";

export interface SavedViewsMenuProps {
  tableKey: SavedViewTableKey;
  currentState: SavedTableViewState;
  /** The table differs from its default filters, sort, columns or density. */
  isModified: boolean;
  onApply: (state: SavedTableViewState) => void;
  onReset: () => void;
}

const ACTION_BUTTON =
  "flex h-6 w-6 shrink-0 cursor-pointer items-center justify-center rounded-[var(--radius-control)] text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-50";

const MENU_ACTION =
  "flex w-full cursor-pointer items-center gap-2 rounded-[var(--radius-control)] px-2 py-1.5 text-left text-xs font-medium text-foreground transition-colors hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring";

export function SavedViewsMenu({
  tableKey,
  currentState,
  isModified,
  onApply,
  onReset,
}: SavedViewsMenuProps) {
  const t = useTranslations("crm.savedViews");
  const tCommon = useTranslations("common");
  const tErrors = useTranslations("errors.kinds");
  const canManageOrganization = useCan(PERMISSIONS.orgManage);
  const viewsQuery = useSavedViews(tableKey);
  const { create, update, remove } = useSavedViewMutations(tableKey);

  const [open, setOpen] = useState(false);
  const [activeViewId, setActiveViewId] = useState<string | null>(null);
  const [updatingId, setUpdatingId] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [saveOpen, setSaveOpen] = useState(false);
  const [editingView, setEditingView] = useState<SavedTableView | null>(null);
  const [deletingView, setDeletingView] = useState<SavedTableView | null>(null);

  const views = viewsQuery.data ?? [];
  const activeView = views.find((view) => view.id === activeViewId) ?? null;
  const canReset = activeView !== null || isModified;
  const queryError = viewsQuery.error
    ? describeError(toApiError(viewsQuery.error), (kind) => tErrors(kind))
    : null;

  function handleApply(view: SavedTableView) {
    onApply(view.state);
    setActiveViewId(view.id);
    setOpen(false);
  }

  function handleReset() {
    onReset();
    setActiveViewId(null);
    setOpen(false);
  }

  async function handleUpdateWithCurrentState(view: SavedTableView) {
    setActionError(null);
    setUpdatingId(view.id);
    try {
      await update(view.id, {
        name: view.name,
        isShared: view.isShared,
        state: currentState,
        version: view.version,
      });
      setActiveViewId(view.id);
      showSuccessToast(t("updated", { name: view.name }));
    } catch (caught) {
      setActionError(
        describeError(toApiError(caught), (kind) => tErrors(kind)),
      );
    } finally {
      setUpdatingId(null);
    }
  }

  function openCreateDialog() {
    setOpen(false);
    setActionError(null);
    setEditingView(null);
    setSaveOpen(true);
  }

  function openEditDialog(view: SavedTableView) {
    setOpen(false);
    setActionError(null);
    setEditingView(view);
    setSaveOpen(true);
  }

  function openDeleteDialog(view: SavedTableView) {
    setOpen(false);
    setActionError(null);
    setDeletingView(view);
  }

  async function handleSave(values: { name: string; isShared: boolean }) {
    if (editingView) {
      await update(editingView.id, {
        name: values.name,
        isShared: values.isShared,
        state: editingView.state,
        version: editingView.version,
      });
      showSuccessToast(t("renamed", { name: values.name }));
      return;
    }
    const created = await create({
      tableKey,
      name: values.name,
      isShared: values.isShared,
      state: currentState,
    });
    setActiveViewId(created.id);
    showSuccessToast(t("saved", { name: values.name }));
  }

  async function handleDelete() {
    if (!deletingView) return;
    await remove(deletingView.id);
    if (activeViewId === deletingView.id) setActiveViewId(null);
    showSuccessToast(t("deleted", { name: deletingView.name }));
  }

  return (
    <>
      <Popover.Root open={open} onOpenChange={setOpen}>
        <Popover.Trigger asChild>
          <Button
            variant="secondary"
            className="gap-1.5 px-2.5 text-xs"
            title={t("title")}
          >
            <Bookmark className="h-3.5 w-3.5 text-muted-foreground" />
            {activeView ? (
              <span className="inline-flex max-w-36 items-center rounded-[var(--radius-control)] bg-muted px-1.5 py-0.5 text-[11px] font-medium text-foreground">
                <span className="truncate">{activeView.name}</span>
              </span>
            ) : (
              <span>{t("trigger")}</span>
            )}
          </Button>
        </Popover.Trigger>

        <Popover.Portal>
          <Popover.Content
            align="end"
            sideOffset={6}
            className="z-50 w-80 rounded-[var(--radius-card)] border border-border bg-card p-2 shadow-floating"
          >
            <div className="flex items-center justify-between px-1.5 pb-1.5">
              <span className="text-xs font-semibold text-foreground">
                {t("title")}
              </span>
            </div>

            {actionError ? <Alert tone="error">{actionError}</Alert> : null}

            {queryError ? (
              <div className="space-y-2 px-0.5 py-1">
                <Alert tone="error">{queryError}</Alert>
                <Button
                  type="button"
                  variant="secondary"
                  onClick={() => void viewsQuery.refetch()}
                  className="px-2.5 text-xs"
                >
                  {t("retry")}
                </Button>
              </div>
            ) : viewsQuery.isPending && !viewsQuery.data ? (
              <div aria-busy="true" className="space-y-1.5 px-1 py-1">
                <span className="block h-6 animate-pulse rounded bg-muted motion-reduce:animate-none" />
                <span className="block h-6 animate-pulse rounded bg-muted motion-reduce:animate-none" />
              </div>
            ) : views.length === 0 ? (
              <p className="px-1.5 py-1.5 text-xs text-muted-foreground">
                {t("empty")}
              </p>
            ) : (
              <ul className="max-h-64 space-y-0.5 overflow-y-auto">
                {views.map((view) => {
                  const active = view.id === activeViewId;
                  const canEdit = view.isShared
                    ? canManageOrganization
                    : view.isOwner;
                  const updating = updatingId === view.id;
                  return (
                    <li
                      key={view.id}
                      className={cn(
                        "flex items-center gap-1 rounded-[var(--radius-control)] transition-colors hover:bg-muted/60",
                        active && "bg-muted/80",
                      )}
                    >
                      <button
                        type="button"
                        onClick={() => handleApply(view)}
                        aria-current={active ? "true" : undefined}
                        className="flex min-w-0 flex-1 cursor-pointer items-center gap-1.5 rounded-[var(--radius-control)] px-2 py-1.5 text-left text-xs focus-visible:outline-2 focus-visible:outline-ring"
                      >
                        {active ? (
                          <Check
                            className="h-3.5 w-3.5 shrink-0 text-foreground"
                            aria-hidden="true"
                          />
                        ) : null}
                        <span className="truncate font-medium text-foreground">
                          {view.name}
                        </span>
                        {view.isShared ? (
                          <Badge
                            tone="neutral"
                            shape="pill"
                            className="shrink-0"
                          >
                            {t("shared")}
                          </Badge>
                        ) : null}
                      </button>
                      {canEdit ? (
                        <div className="flex shrink-0 items-center gap-0.5 pr-1">
                          <button
                            type="button"
                            onClick={() =>
                              void handleUpdateWithCurrentState(view)
                            }
                            disabled={updatingId !== null}
                            aria-label={t("updateAria", { name: view.name })}
                            title={t("update")}
                            className={ACTION_BUTTON}
                          >
                            {updating ? (
                              <Loader2
                                className="h-3.5 w-3.5 animate-spin"
                                aria-hidden="true"
                              />
                            ) : (
                              <RefreshCw
                                className="h-3.5 w-3.5"
                                aria-hidden="true"
                              />
                            )}
                          </button>
                          <button
                            type="button"
                            onClick={() => openEditDialog(view)}
                            disabled={updatingId !== null}
                            aria-label={t("renameAria", { name: view.name })}
                            title={t("rename")}
                            className={ACTION_BUTTON}
                          >
                            <Pencil
                              className="h-3.5 w-3.5"
                              aria-hidden="true"
                            />
                          </button>
                          <button
                            type="button"
                            onClick={() => openDeleteDialog(view)}
                            disabled={updatingId !== null}
                            aria-label={t("deleteAria", { name: view.name })}
                            title={t("delete")}
                            className={cn(
                              ACTION_BUTTON,
                              "hover:bg-destructive/10 hover:text-destructive",
                            )}
                          >
                            <Trash2
                              className="h-3.5 w-3.5"
                              aria-hidden="true"
                            />
                          </button>
                        </div>
                      ) : null}
                    </li>
                  );
                })}
              </ul>
            )}

            <div className="my-2 h-px bg-border" />

            <div className="space-y-0.5">
              <button
                type="button"
                onClick={openCreateDialog}
                className={MENU_ACTION}
              >
                <BookmarkPlus
                  className="h-3.5 w-3.5 text-muted-foreground"
                  aria-hidden="true"
                />
                <span>{t("saveCurrent")}</span>
              </button>
              {canReset ? (
                <button
                  type="button"
                  onClick={handleReset}
                  className={MENU_ACTION}
                >
                  <RotateCcw
                    className="h-3.5 w-3.5 text-muted-foreground"
                    aria-hidden="true"
                  />
                  <span>{t("reset")}</span>
                </button>
              ) : null}
            </div>
          </Popover.Content>
        </Popover.Portal>
      </Popover.Root>

      <SaveViewDialog
        open={saveOpen}
        onOpenChange={(nextOpen) => {
          setSaveOpen(nextOpen);
          if (!nextOpen) setEditingView(null);
        }}
        title={editingView ? t("dialog.renameTitle") : t("dialog.saveTitle")}
        description={
          editingView
            ? t("dialog.renameDescription")
            : t("dialog.saveDescription")
        }
        submitLabel={editingView ? t("dialog.renameSubmit") : t("dialog.save")}
        initialName={editingView?.name ?? ""}
        initialShared={editingView?.isShared ?? false}
        canShare={canManageOrganization}
        onSubmit={handleSave}
      />

      <ConfirmDialog
        open={deletingView !== null}
        onOpenChange={(nextOpen) => {
          if (!nextOpen) setDeletingView(null);
        }}
        title={t("deleteConfirm.title")}
        description={t("deleteConfirm.description", {
          name: deletingView?.name ?? "",
        })}
        confirmLabel={t("delete")}
        cancelLabel={tCommon("cancel")}
        onConfirm={handleDelete}
        destructive
      />
    </>
  );
}
