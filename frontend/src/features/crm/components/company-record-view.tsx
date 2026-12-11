"use client";

import { ExternalLink, Globe, MapPin } from "lucide-react";
import { useTranslations } from "next-intl";

import { InlineEdit } from "@/components/ui/inline-edit";
import { Skeleton } from "@/components/ui/skeleton";
import { PERMISSIONS } from "@/constants/permissions";
import { contactRecordRoute, ROUTES } from "@/constants/routes";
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
import { RecordTabs } from "@/features/crm/components/record-tabs";
import { useCompany } from "@/features/crm/hooks/use-company";
import { useContacts } from "@/features/crm/hooks/use-contacts";
import { useCrmDocumentTitle } from "@/features/crm/hooks/use-crm-document-title";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { useCrmRecordDelete } from "@/features/crm/hooks/use-crm-record-delete";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import { useRecordTab } from "@/features/crm/hooks/use-record-tab";
import { nextCustomFieldValues } from "@/features/crm/lib/next-custom-field-values";
import { RecordDealsPanel } from "@/features/deals/components/record-deals-panel";
import { TasksPanel } from "@/features/tasks/components/tasks-panel";
import { ActivityTimeline } from "@/features/timeline/components/activity-timeline";
import { useCan } from "@/features/session/components/can";
import { Link } from "@/i18n/navigation";
import { showSuccessToast } from "@/lib/toasts";

const TAB_KEYS = [
  "overview",
  "timeline",
  "tasks",
  "deals",
  "contacts",
] as const;
type TabKey = (typeof TAB_KEYS)[number];

function CompanyContactsTable({ companyId }: { companyId: string }) {
  const t = useTranslations("crm.companies");
  const tContacts = useTranslations("crm.contacts");
  const contactsQuery = useContacts({ companyId, limit: 20 });
  const contacts = contactsQuery.data?.items ?? [];

  if (contactsQuery.isPending) {
    return (
      <div className="space-y-2 p-4">
        <Skeleton className="h-8 w-full" />
        <Skeleton className="h-8 w-full" />
      </div>
    );
  }

  if (contacts.length === 0) {
    return (
      <div className="rounded-[var(--radius-card)] border border-dashed border-border p-8 text-center bg-card/40">
        <p className="text-sm font-semibold text-foreground">
          {t("record.placeholders.contacts.title")}
        </p>
        <p className="mt-1 text-xs text-muted-foreground">
          {t("record.placeholders.contacts.description")}
        </p>
      </div>
    );
  }

  return (
    <div className="rounded-[var(--radius-card)] border border-border bg-card overflow-hidden">
      <table className="w-full text-left text-xs">
        <thead className="border-b border-border bg-muted/60 text-muted-foreground font-semibold">
          <tr>
            <th className="py-2.5 px-4">{tContacts("columns.name")}</th>
            <th className="py-2.5 px-4">{tContacts("columns.email")}</th>
            <th className="py-2.5 px-4">{tContacts("columns.phone")}</th>
            <th className="py-2.5 px-4">{tContacts("columns.jobTitle")}</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {contacts.map((c) => (
            <tr key={c.id} className="hover:bg-muted/40 transition-colors">
              <td className="py-2.5 px-4 font-medium">
                <Link
                  href={contactRecordRoute(c.id)}
                  className="text-info hover:underline"
                >
                  {[c.firstName, c.lastName].filter(Boolean).join(" ")}
                </Link>
              </td>
              <td className="py-2.5 px-4 text-muted-foreground">
                {c.email ?? "—"}
              </td>
              <td className="py-2.5 px-4 text-muted-foreground">
                {c.phone ?? "—"}
              </td>
              <td className="py-2.5 px-4 text-muted-foreground">
                {c.jobTitle ?? "—"}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function CompanyRecordView({ id }: { id: string }) {
  const t = useTranslations("crm.companies");
  const tCrm = useTranslations("crm");

  const canWrite = useCan(PERMISSIONS.companiesWrite);

  const [activeTab, setActiveTab] = useRecordTab(TAB_KEYS, "overview");

  const companyQuery = useCompany(id);
  const customFieldsQuery = useCustomFields("company");

  const {
    updateCompany,
    deleteCompany,
    restoreCompany,
    bulkAssignCompanyOwner,
  } = useCrmMutations();

  useCrmDocumentTitle(companyQuery.data?.name);

  const { confirmOpen, setConfirmOpen, handleDelete } = useCrmRecordDelete({
    namespace: "crm.companies",
    deleteEntity: () => deleteCompany(id),
    restoreEntity: () => restoreCompany(id),
    listRoute: ROUTES.companies,
    recordRoute: `${ROUTES.companies}/${id}`,
  });

  if (companyQuery.isPending || companyQuery.isError || !companyQuery.data) {
    return (
      <CrmRecordLoadState
        query={companyQuery}
        backHref={ROUTES.companies}
        backLabel={t("record.back")}
      />
    );
  }

  const company = companyQuery.data;
  const customFieldDefs = customFieldsQuery.data ?? [];

  async function handleFieldSave(
    field: "name" | "domain" | "country" | "industry",
    value: string | null,
  ) {
    await updateCompany(company.id, {
      version: company.version,
      name: field === "name" ? value : company.name,
      domain: field === "domain" ? value : company.domain,
      country: field === "country" ? value : company.country,
      industry: field === "industry" ? value : company.industry,
    });
    showSuccessToast(tCrm("customFields.updated"));
  }

  async function handleCustomFieldSave(key: string, value: unknown) {
    await updateCompany(company.id, {
      version: company.version,
      name: company.name,
      domain: company.domain,
      country: company.country,
      industry: company.industry,
      customFields: nextCustomFieldValues(
        customFieldDefs,
        company.customFields as Record<string, unknown>,
        key,
        value,
      ),
    });
    showSuccessToast(tCrm("customFields.updated"));
  }

  const websiteUrl = company.domain
    ? company.domain.startsWith("http")
      ? company.domain
      : `https://${company.domain}`
    : null;

  const tabItems = [
    {
      key: "overview" as const,
      label: t("record.sections.overview"),
      content: (
        <CrmRecordCustomFieldsPanel
          namespace="crm.companies"
          definitions={customFieldDefs}
          values={company.customFields as Record<string, unknown>}
          onSave={handleCustomFieldSave}
          disabled={!canWrite}
        />
      ),
    },
    {
      key: "timeline" as const,
      label: t("record.sections.timeline"),
      content: <ActivityTimeline subject={{ companyId: id }} />,
    },
    {
      key: "tasks" as const,
      label: t("record.sections.tasks"),
      content: (
        <TasksPanel
          subject={{
            companyId: id,
            companyName: company?.name,
          }}
        />
      ),
    },
    {
      key: "deals" as const,
      label: t("record.sections.deals"),
      content: (
        <RecordDealsPanel
          subject={{ kind: "company", id, name: company.name }}
        />
      ),
    },
    {
      key: "contacts" as const,
      label: t("record.sections.contacts"),
      content: <CompanyContactsTable companyId={id} />,
    },
  ];

  return (
    <div className="space-y-6">
      <div>
        <CrmRecordBackLink href={ROUTES.companies} label={t("record.back")} />
      </div>

      {/* Main Header Card */}
      <div className="rounded-[var(--radius-card)] border border-border bg-card p-6 space-y-5 shadow-sm">
        <div className="flex flex-col sm:flex-row sm:items-start justify-between gap-4">
          <div className="space-y-1">
            <h1 className="text-xl font-bold tracking-tight text-foreground">
              <InlineEdit
                disabled={!canWrite}
                value={company.name}
                onSave={(v) => handleFieldSave("name", v)}
                placeholder={t("record.fields.name")}
                ariaLabel={t("record.fields.name")}
                className="text-xl font-bold tracking-tight px-1 py-0.5"
              />
            </h1>

            <div className="text-xs text-muted-foreground">
              <InlineEdit
                disabled={!canWrite}
                value={company.industry ?? ""}
                onSave={(v) => handleFieldSave("industry", v || null)}
                placeholder={t("record.fields.industry")}
                ariaLabel={t("record.fields.industry")}
              />
            </div>
          </div>

          <CrmRecordDeleteButton
            permission={PERMISSIONS.companiesDelete}
            label={t("record.delete")}
            onClick={() => setConfirmOpen(true)}
          />
        </div>

        {/* Info Grid */}
        <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-3 gap-4 pt-3 border-t border-border/60">
          <CrmRecordInfoField icon={Globe} label={t("record.fields.domain")}>
            <div className="flex items-center gap-2">
              <InlineEdit
                disabled={!canWrite}
                value={company.domain ?? ""}
                onSave={(v) => handleFieldSave("domain", v || null)}
                placeholder={t("record.fields.domain")}
                ariaLabel={t("record.fields.domain")}
              />
              {websiteUrl && (
                <a
                  href={websiteUrl}
                  target="_blank"
                  rel="noreferrer"
                  className="text-info hover:underline"
                  aria-label={t("preview.visitWebsite")}
                >
                  <ExternalLink className="h-3.5 w-3.5" />
                </a>
              )}
            </div>
          </CrmRecordInfoField>

          <CrmRecordInfoField icon={MapPin} label={t("record.fields.country")}>
            <InlineEdit
              disabled={!canWrite}
              value={company.country ?? ""}
              onSave={(v) =>
                handleFieldSave("country", v ? v.toUpperCase() : null)
              }
              placeholder={t("record.fields.country")}
              ariaLabel={t("record.fields.country")}
            />
          </CrmRecordInfoField>

          <CrmRecordOwnerField
            namespace="crm.companies"
            ownerUserId={company.ownerUserId}
            ownerDisplayName={company.ownerDisplayName}
            ownerEmail={company.ownerEmail}
            disabled={!canWrite}
            onAssign={(ownerId) =>
              bulkAssignCompanyOwner([company.id], ownerId)
            }
          />
        </div>

        {/* Created date */}
        <div className="pt-2 border-t border-border/40 text-xs text-muted-foreground">
          <CrmRecordCreatedAt createdAt={company.createdAt} />
        </div>
      </div>

      {/* Accessible RecordTabs */}
      <RecordTabs
        tabs={tabItems}
        activeTab={activeTab}
        onTabChange={(key: TabKey) => void setActiveTab(key)}
      />

      <CrmRecordDeleteDialog
        namespace="crm.companies"
        open={confirmOpen}
        onOpenChange={setConfirmOpen}
        onConfirm={handleDelete}
      />
    </div>
  );
}
