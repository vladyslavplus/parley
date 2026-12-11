"use client";

import { useTranslations } from "next-intl";

import { PERMISSIONS } from "@/constants/permissions";
import { companyRecordRoute } from "@/constants/routes";
import {
  CrmPreviewDrawer,
  PreviewDetailsGroup,
  PreviewGroup,
  PreviewOwnerGroup,
  PreviewRow,
} from "@/features/crm/components/crm-preview-drawer";
import { useCrmMutations } from "@/features/crm/hooks/use-crm-mutations";
import { useCustomFields } from "@/features/crm/hooks/use-custom-fields";
import type { Company } from "@/features/crm/types";

interface CompanyPreviewDrawerProps {
  company: Company | null;
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

export function CompanyPreviewDrawer({
  company,
  open,
  onOpenChange,
}: CompanyPreviewDrawerProps) {
  const t = useTranslations("crm.companies");
  const customFieldsQuery = useCustomFields("company");
  const { deleteCompany, restoreCompany } = useCrmMutations();

  if (!company) return null;

  const websiteUrl = company.domain
    ? company.domain.startsWith("http")
      ? company.domain
      : `https://${company.domain}`
    : null;

  const hasCompanyDetails = Boolean(
    websiteUrl || company.industry || company.country,
  );

  return (
    <CrmPreviewDrawer
      namespace="crm.companies"
      open={open}
      onOpenChange={onOpenChange}
      title={company.name}
      description={company.industry ?? undefined}
      openRecordHref={companyRecordRoute(company.id)}
      deletePermission={PERMISSIONS.companiesDelete}
      deleteEntity={() => deleteCompany(company.id)}
      restoreEntity={() => restoreCompany(company.id)}
    >
      {hasCompanyDetails && (
        <PreviewGroup title={t("preview.groups.companyDetails")}>
          {websiteUrl && (
            <PreviewRow label={t("record.fields.domain")}>
              <a
                href={websiteUrl}
                target="_blank"
                rel="noreferrer"
                className="font-mono text-info hover:underline truncate block"
              >
                {company.domain}
              </a>
            </PreviewRow>
          )}

          {company.industry && (
            <PreviewRow
              label={t("record.fields.industry")}
              valueClassName="font-medium text-foreground truncate text-right"
            >
              {company.industry}
            </PreviewRow>
          )}

          {company.country && (
            <PreviewRow
              label={t("record.fields.country")}
              valueClassName="font-mono font-medium text-foreground uppercase truncate text-right"
            >
              {company.country}
            </PreviewRow>
          )}
        </PreviewGroup>
      )}

      <PreviewOwnerGroup
        namespace="crm.companies"
        ownerDisplayName={company.ownerDisplayName}
        ownerEmail={company.ownerEmail}
      />

      <PreviewDetailsGroup
        namespace="crm.companies"
        definitions={customFieldsQuery.data ?? []}
        values={company.customFields as Record<string, unknown> | null}
        createdAt={company.createdAt}
      />
    </CrmPreviewDrawer>
  );
}
