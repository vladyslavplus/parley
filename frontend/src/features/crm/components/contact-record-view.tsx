"use client";

import { Building2, Mail, MapPin, Phone, Plus } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";

import { Button } from "@/components/ui/button";
import { InlineEdit } from "@/components/ui/inline-edit";
import { Input } from "@/components/ui/input";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { LIMITS } from "@/constants/limits";
import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";
import { CompanyPicker } from "@/features/crm/components/company-picker";
import {
  CrmRecordBackLink,
  CrmRecordCreatedAt,
  CrmRecordCustomFieldsPanel,
  CrmRecordDeleteButton,
  CrmRecordDeleteDialog,
  CrmRecordInfoField,
  CrmRecordLoadState,
  CrmRecordOwnerField,
} from "@/features/crm/components/crm-record-view";
import { CrmTagBadge } from "@/features/crm/components/crm-tag-badge";
import { RecordTabs } from "@/features/crm/components/record-tabs";
import { useContact } from "@/features/crm/hooks/use-contact";
import { useCrmDocumentTitle } from "@/features/crm/hooks/use-crm-document-title";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { useCrmRecordDelete } from "@/features/crm/hooks/use-crm-record-delete";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import { useRecordTab } from "@/features/crm/hooks/use-record-tab";
import { useTags } from "@/features/crm/hooks/use-tags";
import { nextCustomFieldValues } from "@/features/crm/lib/next-custom-field-values";
import { OrdersPanel } from "@/features/orders/components/orders-panel";
import { useResetOrdersParams } from "@/features/orders/hooks/use-reset-orders-params";
import { RecordDealsPanel } from "@/features/deals/components/record-deals-panel";
import { TasksPanel } from "@/features/tasks/components/tasks-panel";
import { ActivityTimeline } from "@/features/timeline/components/activity-timeline";
import { Can, useCan } from "@/features/session/components/can";
import { ContactScoresPanel } from "@/features/insights/components/contact-scores-panel";
import { toApiError } from "@/lib/errors";
import { showSuccessToast } from "@/lib/toasts";

const TAB_KEYS = [
  "overview",
  "timeline",
  "tasks",
  "deals",
  "orders",
  "scores",
] as const;
type TabKey = (typeof TAB_KEYS)[number];

export function ContactRecordView({ id }: { id: string }) {
  const t = useTranslations("crm.contacts");
  const tCrm = useTranslations("crm");
  const tCommon = useTranslations("common");

  const canWrite = useCan(PERMISSIONS.contactsWrite);
  const canReadOrders = useCan(PERMISSIONS.ordersRead);

  const [activeTab, setActiveTab] = useRecordTab(TAB_KEYS, "overview");
  const resetOrdersParams = useResetOrdersParams();
  const [addTagOpen, setAddTagOpen] = useState(false);
  const [selectedTagId, setSelectedTagId] = useState("");
  const [newTagName, setNewTagName] = useState("");

  const contactQuery = useContact(id);
  const customFieldsQuery = useCustomFields("contact");
  const tagsQuery = useTags();

  const {
    updateContact,
    deleteContact,
    restoreContact,
    attachContactTags,
    detachContactTag,
    createTag,
    bulkAssignContactOwner,
  } = useCrmMutations();

  const contactFullName = contactQuery.data
    ? [contactQuery.data.firstName, contactQuery.data.lastName]
        .filter(Boolean)
        .join(" ")
    : "";
  useCrmDocumentTitle(contactFullName);

  const { confirmOpen, setConfirmOpen, handleDelete } = useCrmRecordDelete({
    namespace: "crm.contacts",
    deleteEntity: () => deleteContact(id),
    restoreEntity: () => restoreContact(id),
    listRoute: ROUTES.contacts,
    recordRoute: `${ROUTES.contacts}/${id}`,
  });

  if (contactQuery.isPending || contactQuery.isError || !contactQuery.data) {
    return (
      <CrmRecordLoadState
        query={contactQuery}
        backHref={ROUTES.contacts}
        backLabel={t("record.back")}
      />
    );
  }

  const contact = contactQuery.data;
  const customFieldDefs = customFieldsQuery.data ?? [];
  const allTags = tagsQuery.data?.items ?? [];
  const tagMap = new Map(allTags.map((tg) => [tg.id, tg]));
  const contactTags = (contact.tagIds ?? [])
    .map((tagId) => tagMap.get(tagId))
    .filter(Boolean);

  const availableTags = allTags.filter(
    (tg) => !(contact.tagIds ?? []).includes(tg.id),
  );

  async function handleFieldSave(
    field:
      | "firstName"
      | "lastName"
      | "email"
      | "phone"
      | "jobTitle"
      | "country"
      | "city"
      | "companyId",
    value: string | null,
  ) {
    try {
      await updateContact(contact.id, {
        version: contact.version,
        firstName: field === "firstName" ? value : contact.firstName,
        lastName: field === "lastName" ? value : contact.lastName,
        email: field === "email" ? value : contact.email,
        phone: field === "phone" ? value : contact.phone,
        jobTitle: field === "jobTitle" ? value : contact.jobTitle,
        country: field === "country" ? value : contact.country,
        city: field === "city" ? value : contact.city,
        companyId: field === "companyId" ? value : contact.companyId,
      });
      showSuccessToast(tCrm("customFields.updated"));
    } catch (err) {
      throw toApiError(err);
    }
  }

  async function handleCustomFieldSave(key: string, value: unknown) {
    try {
      await updateContact(contact.id, {
        version: contact.version,
        firstName: contact.firstName,
        lastName: contact.lastName,
        email: contact.email,
        phone: contact.phone,
        jobTitle: contact.jobTitle,
        country: contact.country,
        city: contact.city,
        companyId: contact.companyId,
        customFields: nextCustomFieldValues(
          customFieldDefs,
          contact.customFields as Record<string, unknown>,
          key,
          value,
        ),
      });
      showSuccessToast(tCrm("customFields.updated"));
    } catch (err) {
      throw toApiError(err);
    }
  }

  async function handleAttachTag() {
    if (!selectedTagId) return;
    await attachContactTags(contact.id, [selectedTagId]);
    setSelectedTagId("");
    setAddTagOpen(false);
    showSuccessToast(tCrm("tags.attached"));
  }

  async function handleCreateAndAttachTag() {
    if (!newTagName.trim()) return;
    try {
      const colorIndex = allTags.length % LIMITS.tagColorCount;
      const created = await createTag(newTagName.trim(), colorIndex);
      await attachContactTags(contact.id, [created.id]);
      setNewTagName("");
      setAddTagOpen(false);
      showSuccessToast(tCrm("tags.attached"));
    } catch {
      // error handled in mutation
    }
  }

  async function handleDetachTag(tagId: string) {
    await detachContactTag(contact.id, tagId);
    showSuccessToast(tCrm("tags.detached"));
  }

  const tabItems = [
    {
      key: "overview" as const,
      label: t("record.sections.overview"),
      content: (
        <CrmRecordCustomFieldsPanel
          namespace="crm.contacts"
          definitions={customFieldDefs}
          values={contact.customFields as Record<string, unknown>}
          onSave={handleCustomFieldSave}
          disabled={!canWrite}
        />
      ),
    },
    {
      key: "timeline" as const,
      label: t("record.sections.timeline"),
      content: <ActivityTimeline subject={{ contactId: id }} />,
    },
    {
      key: "tasks" as const,
      label: t("record.sections.tasks"),
      content: (
        <TasksPanel
          subject={{
            contactId: id,
            contactName: [contact?.firstName, contact?.lastName]
              .filter(Boolean)
              .join(" "),
            companyId: contact?.companyId ?? undefined,
            companyName: contact?.companyName,
          }}
        />
      ),
    },
    {
      key: "deals" as const,
      label: t("record.sections.deals"),
      content: (
        <RecordDealsPanel
          subject={{
            kind: "contact",
            id,
            name:
              [contact.firstName, contact.lastName].filter(Boolean).join(" ") ||
              null,
          }}
        />
      ),
    },
    ...(canReadOrders
      ? [
          {
            key: "orders" as const,
            label: t("record.sections.orders"),
            content: <OrdersPanel contactId={id} />,
          },
        ]
      : []),
    {
      key: "scores" as const,
      label: t("record.sections.scores"),
      content: <ContactScoresPanel contactId={id} />,
    },
  ];

  return (
    <div className="space-y-6">
      <div>
        <CrmRecordBackLink href={ROUTES.contacts} label={t("record.back")} />
      </div>

      {/* Main Header Card */}
      <div className="rounded-[var(--radius-card)] border border-border bg-card p-6 space-y-5 shadow-sm">
        <div className="flex flex-col sm:flex-row sm:items-start justify-between gap-4">
          <div className="space-y-1">
            <h1 className="flex items-center flex-wrap gap-1.5 text-xl font-bold tracking-tight text-foreground">
              <InlineEdit
                disabled={!canWrite}
                value={contact.firstName}
                onSave={(v) => handleFieldSave("firstName", v)}
                placeholder={t("record.fields.firstName")}
                ariaLabel={t("record.fields.firstName")}
                className="text-xl font-bold tracking-tight px-1 py-0.5"
              />
              <InlineEdit
                disabled={!canWrite}
                value={contact.lastName ?? ""}
                onSave={(v) => handleFieldSave("lastName", v || null)}
                placeholder={t("record.fields.lastName")}
                ariaLabel={t("record.fields.lastName")}
                className="text-xl font-bold tracking-tight px-1 py-0.5"
              />
            </h1>

            <div className="text-xs text-muted-foreground">
              <InlineEdit
                disabled={!canWrite}
                value={contact.jobTitle ?? ""}
                onSave={(v) => handleFieldSave("jobTitle", v || null)}
                placeholder={t("record.fields.jobTitle")}
                ariaLabel={t("record.fields.jobTitle")}
              />
            </div>
          </div>

          <CrmRecordDeleteButton
            permission={PERMISSIONS.contactsDelete}
            label={t("record.delete")}
            onClick={() => setConfirmOpen(true)}
          />
        </div>

        {/* Key Info Grid */}
        <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-4 pt-3 border-t border-border/60">
          <CrmRecordInfoField icon={Mail} label={t("record.fields.email")}>
            <InlineEdit
              disabled={!canWrite}
              value={contact.email ?? ""}
              onSave={(v) => handleFieldSave("email", v || null)}
              placeholder={t("record.fields.email")}
              ariaLabel={t("record.fields.email")}
            />
          </CrmRecordInfoField>

          <CrmRecordInfoField icon={Phone} label={t("record.fields.phone")}>
            <InlineEdit
              disabled={!canWrite}
              value={contact.phone ?? ""}
              onSave={(v) => handleFieldSave("phone", v || null)}
              placeholder={t("record.fields.phone")}
              ariaLabel={t("record.fields.phone")}
            />
          </CrmRecordInfoField>

          <CrmRecordInfoField
            icon={Building2}
            label={t("record.fields.company")}
          >
            <div className="pt-0.5">
              <CompanyPicker
                variant="inline"
                disabled={!canWrite}
                value={contact.companyId}
                valueName={contact.companyName}
                placeholder={t("record.fields.noCompany")}
                onChange={async (newCompanyId) => {
                  await handleFieldSave("companyId", newCompanyId);
                }}
              />
            </div>
          </CrmRecordInfoField>

          <CrmRecordOwnerField
            namespace="crm.contacts"
            ownerUserId={contact.ownerUserId}
            ownerDisplayName={contact.ownerDisplayName}
            ownerEmail={contact.ownerEmail}
            disabled={!canWrite}
            onAssign={(ownerId) =>
              bulkAssignContactOwner([contact.id], ownerId)
            }
          />
        </div>

        {/* Additional Info Row: City, Country, Created */}
        <div className="flex flex-wrap items-center gap-6 pt-2 border-t border-border/40 text-xs text-muted-foreground">
          <div className="flex items-center gap-1.5">
            <MapPin className="h-3.5 w-3.5" />
            <InlineEdit
              disabled={!canWrite}
              value={contact.city ?? ""}
              onSave={(v) => handleFieldSave("city", v || null)}
              placeholder={t("record.fields.city")}
              ariaLabel={t("record.fields.city")}
            />
            <span>, </span>
            <InlineEdit
              disabled={!canWrite}
              value={contact.country ?? ""}
              onSave={(v) =>
                handleFieldSave("country", v ? v.toUpperCase() : null)
              }
              placeholder={t("record.fields.country")}
              ariaLabel={t("record.fields.country")}
            />
          </div>

          <CrmRecordCreatedAt createdAt={contact.createdAt} />
        </div>

        {/* Tags Editor */}
        <div className="pt-2 border-t border-border/40 space-y-2">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground uppercase tracking-wider">
              {t("record.sections.tags")}
            </span>
            <Can permission={PERMISSIONS.contactsWrite}>
              {!addTagOpen && (
                <Button
                  variant="secondary"
                  onClick={() => setAddTagOpen(true)}
                  className="h-6 gap-1 text-[11px] px-2"
                >
                  <Plus className="h-3 w-3" />
                  <span>{tCrm("tags.add")}</span>
                </Button>
              )}
            </Can>
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            {contactTags.map((tg) =>
              tg ? (
                <CrmTagBadge
                  key={tg.id}
                  name={tg.name}
                  colorIndex={tg.colorIndex}
                  onRemove={
                    canWrite ? () => void handleDetachTag(tg.id) : undefined
                  }
                />
              ) : null,
            )}

            {contactTags.length === 0 && !addTagOpen && (
              <span className="text-xs text-muted-foreground/60 italic">
                {tCrm("tags.noTags")}
              </span>
            )}

            {addTagOpen && (
              <div className="flex flex-wrap items-center gap-2 p-2 rounded-[var(--radius-control)] border border-border bg-muted/20">
                {availableTags.length > 0 && (
                  <div className="w-36">
                    <Select
                      value={selectedTagId}
                      onValueChange={setSelectedTagId}
                    >
                      <SelectTrigger className="h-7 text-xs bg-background">
                        <SelectValue placeholder={tCrm("tags.select")} />
                      </SelectTrigger>
                      <SelectContent>
                        {availableTags.map((tg) => (
                          <SelectItem key={tg.id} value={tg.id}>
                            {tg.name}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  </div>
                )}

                {availableTags.length > 0 && (
                  <Button
                    variant="primary"
                    onClick={() => void handleAttachTag()}
                    disabled={!selectedTagId}
                    className="h-7 px-2.5 text-xs"
                  >
                    {tCrm("tags.add")}
                  </Button>
                )}

                <div className="flex items-center gap-1">
                  <Input
                    placeholder={tCrm("tags.name")}
                    value={newTagName}
                    onChange={(e) => setNewTagName(e.target.value)}
                    className="h-7 w-28 text-xs bg-background"
                  />
                  <Button
                    variant="secondary"
                    disabled={!newTagName.trim()}
                    onClick={() => void handleCreateAndAttachTag()}
                    className="h-7 px-2 text-xs"
                  >
                    {tCrm("tags.create")}
                  </Button>
                </div>

                <Button
                  variant="secondary"
                  onClick={() => {
                    setAddTagOpen(false);
                    setSelectedTagId("");
                    setNewTagName("");
                  }}
                  className="h-7 px-2 text-xs text-muted-foreground"
                >
                  {tCommon("cancel")}
                </Button>
              </div>
            )}
          </div>
        </div>
      </div>

      {/* Accessible RecordTabs */}
      <RecordTabs
        tabs={tabItems}
        activeTab={activeTab}
        onTabChange={(key: TabKey) => {
          if (key !== "orders") void resetOrdersParams();
          void setActiveTab(key);
        }}
      />

      <CrmRecordDeleteDialog
        namespace="crm.contacts"
        open={confirmOpen}
        onOpenChange={setConfirmOpen}
        onConfirm={handleDelete}
      />
    </div>
  );
}
