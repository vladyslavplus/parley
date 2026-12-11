"use client";

import { ExternalLink, Trash2 } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import type { ReactNode } from "react";

import { Button } from "@/components/ui/button";
import { Drawer } from "@/components/ui/drawer";
import type { Permission } from "@/constants/permissions";
import type {
  CrmEntityNamespace,
  CustomFieldDefinition,
} from "@/features/crm/types";
import { useSoftDeleteWithUndo } from "@/features/crm/hooks/use-soft-delete-with-undo";
import { Can } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { formatDate } from "@/lib/formatters";

interface DrawerProps {
  namespace: CrmEntityNamespace;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description?: string;
  openRecordHref: string;
  deletePermission: Permission;
  deleteEntity: () => Promise<void>;
  restoreEntity: () => Promise<unknown>;
  children: ReactNode;
}

export function CrmPreviewDrawer({
  namespace,
  open,
  onOpenChange,
  title,
  description,
  openRecordHref,
  deletePermission,
  deleteEntity,
  restoreEntity,
  children,
}: DrawerProps) {
  const t = useTranslations(namespace);

  const { handleDelete } = useSoftDeleteWithUndo({
    deleteEntity,
    restoreEntity,
    deletedMessage: t("record.deleted"),
    onDeleted: () => {
      onOpenChange(false);
    },
  });

  return (
    <Drawer
      open={open}
      onOpenChange={onOpenChange}
      caption={t("columns.name")}
      title={title}
      description={description}
      footer={
        <div className="flex items-center justify-between gap-2 w-full">
          <Can permission={deletePermission}>
            <Button
              variant="secondary"
              className="text-xs text-destructive border-border hover:bg-destructive/10 hover:border-destructive/40 gap-1.5 px-2.5 whitespace-nowrap shrink-0"
              onClick={handleDelete}
            >
              <Trash2 className="h-3.5 w-3.5 shrink-0" />
              <span>{t("preview.delete")}</span>
            </Button>
          </Can>
          <div className="flex items-center gap-2 ml-auto shrink-0">
            <Button
              variant="secondary"
              className="text-xs px-3 whitespace-nowrap shrink-0"
              onClick={() => onOpenChange(false)}
            >
              {t("preview.back")}
            </Button>
            <Link
              href={openRecordHref}
              className="inline-flex items-center justify-center gap-1.5 rounded-[var(--radius-control)] bg-primary text-primary-foreground px-3 text-xs font-medium hover:bg-primary/90 transition-colors whitespace-nowrap shrink-0"
            >
              <span>{t("preview.openRecord")}</span>
              <ExternalLink className="h-3.5 w-3.5 shrink-0" />
            </Link>
          </div>
        </div>
      }
    >
      <div className="space-y-5 text-sm">{children}</div>
    </Drawer>
  );
}

export function PreviewGroup({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}) {
  return (
    <section className="space-y-2">
      <h4 className="text-xs font-semibold text-muted-foreground">{title}</h4>
      <dl className="divide-y divide-border/60 rounded-[var(--radius-control)] border border-border bg-card/60 px-3.5 py-1">
        {children}
      </dl>
    </section>
  );
}

export function PreviewRow({
  label,
  valueClassName = "min-w-0 text-right",
  children,
}: {
  label: string;
  valueClassName?: string;
  children: ReactNode;
}) {
  return (
    <div className="flex items-baseline justify-between gap-3 py-2 text-xs">
      <dt className="text-muted-foreground shrink-0">{label}</dt>
      <dd className={valueClassName}>{children}</dd>
    </div>
  );
}

export function PreviewOwnerGroup({
  namespace,
  ownerDisplayName,
  ownerEmail,
}: {
  namespace: CrmEntityNamespace;
  ownerDisplayName?: string | null;
  ownerEmail?: string | null;
}) {
  const t = useTranslations(namespace);

  if (!ownerDisplayName && !ownerEmail) return null;

  return (
    <PreviewGroup title={t("preview.groups.ownership")}>
      <PreviewRow label={t("record.fields.owner")}>
        {ownerDisplayName ? (
          <div className="flex flex-col items-end min-w-0">
            <span className="font-medium text-foreground truncate max-w-full">
              {ownerDisplayName}
            </span>
            {ownerEmail && ownerEmail !== ownerDisplayName && (
              <span className="font-mono text-[11px] text-muted-foreground truncate max-w-full">
                {ownerEmail}
              </span>
            )}
          </div>
        ) : (
          <span className="font-mono text-foreground truncate block">
            {ownerEmail}
          </span>
        )}
      </PreviewRow>
    </PreviewGroup>
  );
}

export function PreviewDetailsGroup({
  namespace,
  leading,
  definitions,
  values,
  createdAt,
}: {
  namespace: CrmEntityNamespace;
  leading?: ReactNode;
  definitions: CustomFieldDefinition[];
  values: Record<string, unknown> | null | undefined;
  createdAt?: string | null;
}) {
  const t = useTranslations(namespace);
  const tCrm = useTranslations("crm");
  const locale = useLocale();

  const customValues = values ?? {};
  const entries = definitions.flatMap((def) => {
    const val = customValues[def.key];
    if (val === undefined || val === null || val === "") return [];
    const displayVal =
      def.fieldType === "boolean"
        ? val
          ? tCrm("customFields.yes")
          : tCrm("customFields.no")
        : String(val);
    return [{ key: def.key, label: def.label, value: displayVal }];
  });

  if (!leading && entries.length === 0 && !createdAt) return null;

  return (
    <PreviewGroup title={t("preview.groups.details")}>
      {leading}
      {entries.map((entry) => (
        <PreviewRow
          key={entry.key}
          label={entry.label}
          valueClassName="font-medium text-foreground truncate text-right"
        >
          {entry.value}
        </PreviewRow>
      ))}
      {createdAt && (
        <PreviewRow
          label={t("columns.created")}
          valueClassName="font-medium text-foreground tabular-nums text-right"
        >
          {formatDate(createdAt, locale)}
        </PreviewRow>
      )}
    </PreviewGroup>
  );
}
