import type { Metadata } from "next";
import { getTranslations } from "next-intl/server";
import { notFound } from "next/navigation";
import { ViewTransition } from "react";

import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";
import { VIEW_TRANSITION_CLASSES } from "@/constants/view-transitions";
import { CsvImportWizard } from "@/features/imports/components/csv-import-wizard";
import { RequirePermission } from "@/features/session/components/require-permission";
import { isAppLocale } from "@/i18n/routing";

export async function generateMetadata({
  params,
}: {
  params: Promise<{ locale: string }>;
}): Promise<Metadata> {
  const { locale } = await params;
  if (!isAppLocale(locale)) notFound();
  const t = await getTranslations({ locale, namespace: "crm.import" });
  return { title: t("kind.orders.title") };
}

export default async function OrderImportPage({
  params,
}: {
  params: Promise<{ locale: string }>;
}) {
  const { locale } = await params;
  if (!isAppLocale(locale)) notFound();
  return (
    <ViewTransition enter={VIEW_TRANSITION_CLASSES.revealEnter} default="none">
      <RequirePermission
        permission={PERMISSIONS.ordersWrite}
        redirectTo={ROUTES.orders}
      >
        <CsvImportWizard kind="orders" />
      </RequirePermission>
    </ViewTransition>
  );
}
