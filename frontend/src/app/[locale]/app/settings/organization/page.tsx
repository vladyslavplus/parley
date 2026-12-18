import type { Metadata } from "next";
import { getTranslations } from "next-intl/server";
import { notFound } from "next/navigation";

import { PERMISSIONS } from "@/constants/permissions";
import { DeliveryWebhookCard } from "@/features/campaigns/components/delivery-webhook-card";
import { OrderWebhookCard } from "@/features/orders/components/order-webhook-card";
import { OrganizationForm } from "@/features/organization/components/organization-form";
import { Can } from "@/features/session/components/can";
import { isAppLocale } from "@/i18n/routing";

export async function generateMetadata({
  params,
}: {
  params: Promise<{ locale: string }>;
}): Promise<Metadata> {
  const { locale } = await params;
  if (!isAppLocale(locale)) notFound();
  const t = await getTranslations({
    locale,
    namespace: "settings.organization",
  });
  return { title: t("title") };
}

export default async function SettingsOrganizationFormPage({
  params,
}: {
  params: Promise<{ locale: string }>;
}) {
  const { locale } = await params;
  if (!isAppLocale(locale)) notFound();
  const t = await getTranslations("settings.organization");

  return (
    <section className="flex flex-col gap-4">
      <h1 className="text-xl font-semibold">{t("title")}</h1>
      <OrganizationForm />
      <Can permission={PERMISSIONS.orgManage}>
        <OrderWebhookCard />
        <DeliveryWebhookCard />
      </Can>
    </section>
  );
}
