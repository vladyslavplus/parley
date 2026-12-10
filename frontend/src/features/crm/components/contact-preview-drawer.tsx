"use client";

import { useTranslations } from "next-intl";

import { PERMISSIONS } from "@/constants/permissions";
import { companyRecordRoute, contactRecordRoute } from "@/constants/routes";
import {
  CrmPreviewDrawer,
  PreviewDetailsGroup,
  PreviewGroup,
  PreviewOwnerGroup,
  PreviewRow,
} from "@/features/crm/components/crm-preview-drawer";
import { CrmTagBadge } from "@/features/crm/components/crm-tag-badge";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import { useTags } from "@/features/crm/hooks/use-tags";
import type { Contact } from "@/features/crm/types";
import { Link } from "@/i18n/navigation";

interface ContactPreviewDrawerProps {
  contact: Contact | null;
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

export function ContactPreviewDrawer({
  contact,
  open,
  onOpenChange,
}: ContactPreviewDrawerProps) {
  const t = useTranslations("crm.contacts");
  const tagsQuery = useTags();
  const customFieldsQuery = useCustomFields("contact");
  const { deleteContact, restoreContact } = useCrmMutations();

  if (!contact) return null;

  const fullName = `${contact.firstName} ${contact.lastName ?? ""}`.trim();
  const allTags = tagsQuery.data?.items ?? [];
  const tagMap = new Map(allTags.map((tg) => [tg.id, tg]));
  const resolvedTags = (contact.tagIds ?? [])
    .map((tagId) => tagMap.get(tagId))
    .filter((tg): tg is NonNullable<typeof tg> => Boolean(tg));

  const locationValue = [contact.city, contact.country]
    .filter(Boolean)
    .join(", ");
  const hasContactDetails = Boolean(
    contact.email ||
    contact.phone ||
    contact.companyName ||
    contact.companyId ||
    contact.jobTitle ||
    locationValue,
  );

  return (
    <CrmPreviewDrawer
      namespace="crm.contacts"
      open={open}
      onOpenChange={onOpenChange}
      title={fullName}
      description={contact.jobTitle ?? undefined}
      openRecordHref={contactRecordRoute(contact.id)}
      deletePermission={PERMISSIONS.contactsDelete}
      deleteEntity={() => deleteContact(contact.id)}
      restoreEntity={() => restoreContact(contact.id)}
    >
      {hasContactDetails && (
        <PreviewGroup title={t("preview.groups.contactDetails")}>
          {contact.email && (
            <PreviewRow label={t("record.fields.email")}>
              <a
                href={`mailto:${contact.email}`}
                className="font-mono text-info hover:underline truncate block"
              >
                {contact.email}
              </a>
            </PreviewRow>
          )}

          {contact.phone && (
            <PreviewRow label={t("record.fields.phone")}>
              <a
                href={`tel:${contact.phone}`}
                className="font-mono text-foreground hover:underline truncate block"
              >
                {contact.phone}
              </a>
            </PreviewRow>
          )}

          {(contact.companyName || contact.companyId) && (
            <PreviewRow label={t("record.fields.company")}>
              {contact.companyId ? (
                <Link
                  href={companyRecordRoute(contact.companyId)}
                  className="font-medium text-info hover:underline truncate block"
                >
                  {contact.companyName || t("preview.viewCompany")}
                </Link>
              ) : (
                <span className="font-medium text-foreground truncate block">
                  {contact.companyName}
                </span>
              )}
            </PreviewRow>
          )}

          {contact.jobTitle && (
            <PreviewRow
              label={t("record.fields.jobTitle")}
              valueClassName="font-medium text-foreground truncate text-right"
            >
              {contact.jobTitle}
            </PreviewRow>
          )}

          {locationValue && (
            <PreviewRow
              label={t("preview.fields.location")}
              valueClassName="font-medium text-foreground truncate text-right"
            >
              {locationValue}
            </PreviewRow>
          )}
        </PreviewGroup>
      )}

      <PreviewOwnerGroup
        namespace="crm.contacts"
        ownerDisplayName={contact.ownerDisplayName}
        ownerEmail={contact.ownerEmail}
      />

      <PreviewDetailsGroup
        namespace="crm.contacts"
        leading={
          resolvedTags.length > 0 && (
            <div className="flex items-start justify-between gap-3 py-2 text-xs">
              <dt className="text-muted-foreground shrink-0 pt-0.5">
                {t("record.sections.tags")}
              </dt>
              <dd className="flex flex-wrap justify-end gap-1.5">
                {resolvedTags.map((tg) => (
                  <CrmTagBadge
                    key={tg.id}
                    name={tg.name}
                    colorIndex={tg.colorIndex}
                  />
                ))}
              </dd>
            </div>
          )
        }
        definitions={customFieldsQuery.data ?? []}
        values={contact.customFields as Record<string, unknown> | null}
        createdAt={contact.createdAt}
      />
    </CrmPreviewDrawer>
  );
}
