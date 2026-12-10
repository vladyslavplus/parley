"use client";

import {
  ArrowLeft,
  Calendar,
  RefreshCw,
  Trash2,
  User,
  type LucideIcon,
} from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import type { ReactNode } from "react";
import type { UseQueryResult } from "@tanstack/react-query";

import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/confirm-dialog";
import { Skeleton } from "@/components/ui/skeleton";
import type { Permission } from "@/constants/permissions";
import { OwnerPicker } from "@/features/crm/components/owner-picker";
import { CrmCustomFieldsRender } from "@/features/crm/components/crm-custom-fields-render";
import type {
  CrmEntityNamespace,
  CustomFieldDefinition,
} from "@/features/crm/types";
import { Can } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { toApiError } from "@/lib/errors";
import { formatDate } from "@/lib/formatters";
import { showSuccessToast } from "@/lib/toasts";

export function CrmRecordLoadState<T>({
  query,
  backHref,
  backLabel,
}: {
  query: Pick<
    UseQueryResult<T, Error>,
    "error" | "isPending" | "isError" | "refetch"
  >;
  backHref: string;
  backLabel: string;
}) {
  const tCrm = useTranslations("crm");

  if (query.isPending) {
    return (
      <div className="space-y-6">
        <Skeleton className="h-8 w-40" />
        <div className="rounded-[var(--radius-card)] border border-border bg-card p-6 space-y-4">
          <Skeleton className="h-7 w-64" />
          <Skeleton className="h-4 w-48" />
          <div className="grid grid-cols-2 gap-4 pt-4">
            <Skeleton className="h-10 w-full" />
            <Skeleton className="h-10 w-full" />
          </div>
        </div>
      </div>
    );
  }

  const apiError = query.error ? toApiError(query.error) : null;
  const is404 = apiError?.status === 404;

  return (
    <div className="space-y-4">
      <CrmRecordBackLink href={backHref} label={backLabel} />
      <div className="rounded-[var(--radius-card)] border border-border bg-card p-8 text-center space-y-3">
        <p className="text-sm text-muted-foreground">
          {is404 ? tCrm("record.notFound") : tCrm("record.loadError")}
        </p>
        {!is404 && (
          <Button
            variant="secondary"
            onClick={() => query.refetch()}
            className="gap-1.5 text-xs px-3"
          >
            <RefreshCw className="h-3.5 w-3.5" />
            <span>{tCrm("record.retry")}</span>
          </Button>
        )}
      </div>
    </div>
  );
}

export function CrmRecordBackLink({
  href,
  label,
}: {
  href: string;
  label: string;
}) {
  return (
    <Link
      href={href}
      className="inline-flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground transition-colors"
    >
      <ArrowLeft className="h-3.5 w-3.5" />
      <span>{label}</span>
    </Link>
  );
}

export function CrmRecordDeleteButton({
  permission,
  label,
  onClick,
}: {
  permission: Permission;
  label: string;
  onClick: () => void;
}) {
  return (
    <Can permission={permission}>
      <Button
        variant="secondary"
        onClick={onClick}
        className="gap-1.5 text-xs px-3 text-destructive hover:bg-destructive/10 self-start sm:self-auto"
      >
        <Trash2 className="h-3.5 w-3.5" />
        <span>{label}</span>
      </Button>
    </Can>
  );
}

export function CrmRecordDeleteDialog({
  namespace,
  open,
  onOpenChange,
  onConfirm,
}: {
  namespace: CrmEntityNamespace;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onConfirm: () => Promise<void>;
}) {
  const t = useTranslations(namespace);

  return (
    <ConfirmDialog
      open={open}
      onOpenChange={onOpenChange}
      title={t("record.deleteConfirm")}
      description={t("record.deleteConfirmDescription")}
      confirmLabel={t("record.delete")}
      onConfirm={onConfirm}
      destructive
    />
  );
}

export function CrmRecordInfoField({
  icon: Icon,
  label,
  children,
}: {
  icon: LucideIcon;
  label: string;
  children: ReactNode;
}) {
  return (
    <div className="space-y-1">
      <span className="flex items-center gap-1.5 text-xs font-medium text-muted-foreground">
        <Icon className="h-3.5 w-3.5" />
        <span>{label}</span>
      </span>
      {children}
    </div>
  );
}

export function CrmRecordOwnerField({
  namespace,
  ownerUserId,
  ownerDisplayName,
  ownerEmail,
  disabled,
  onAssign,
}: {
  namespace: CrmEntityNamespace;
  ownerUserId: string | null | undefined;
  ownerDisplayName: string | null | undefined;
  ownerEmail: string | null | undefined;
  disabled: boolean;
  onAssign: (ownerId: string) => Promise<void>;
}) {
  const t = useTranslations(namespace);
  const tCrm = useTranslations("crm");

  const ownerLabel =
    ownerDisplayName ??
    ownerEmail ??
    (ownerUserId ? t("record.fields.assigned") : t("record.fields.unassigned"));

  return (
    <CrmRecordInfoField icon={User} label={t("record.fields.owner")}>
      <div className="pt-0.5">
        <OwnerPicker
          variant="inline"
          allowClear={false}
          disabled={disabled}
          value={ownerUserId}
          valueDisplayName={ownerLabel}
          valueEmail={ownerEmail}
          placeholder={t("record.fields.unassigned")}
          onChange={async (newOwnerId) => {
            if (!newOwnerId) return;
            await onAssign(newOwnerId);
            showSuccessToast(tCrm("customFields.updated"));
          }}
        />
      </div>
    </CrmRecordInfoField>
  );
}

export function CrmRecordCreatedAt({
  createdAt,
}: {
  createdAt: string | null | undefined;
}) {
  const tCrm = useTranslations("crm");
  const locale = useLocale();

  return (
    <div className="flex items-center gap-1.5">
      <Calendar className="h-3.5 w-3.5" />
      <span>
        {tCrm("record.createdWithDate", {
          date: formatDate(createdAt ?? "", locale),
        })}
      </span>
    </div>
  );
}

export function CrmRecordCustomFieldsPanel({
  namespace,
  definitions,
  values,
  onSave,
  disabled,
}: {
  namespace: CrmEntityNamespace;
  definitions: CustomFieldDefinition[];
  values: Record<string, unknown>;
  onSave: (key: string, value: unknown) => Promise<void>;
  disabled: boolean;
}) {
  const t = useTranslations(namespace);

  return (
    <div className="space-y-4">
      <h3 className="text-sm font-semibold text-foreground">
        {t("record.sections.customFields")}
      </h3>
      <CrmCustomFieldsRender
        definitions={definitions}
        values={values}
        onSave={onSave}
        disabled={disabled}
      />
    </div>
  );
}
