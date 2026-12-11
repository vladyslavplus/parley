import type { Metadata } from "next";
import { getTranslations } from "next-intl/server";
import { notFound } from "next/navigation";

import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";
import { ModelComparePage } from "@/features/insights/components/model-compare-page";
import { RequirePermission } from "@/features/session/components/require-permission";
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
    namespace: "insights.scoring.compare",
  });
  return { title: t("title") };
}

// Several uplift models side by side. Viewing needs `insights.ml.view`; the
// "Make active" actions appear only with `insights.ml.manage`.
export default async function SettingsMlModelComparePage({
  params,
}: {
  params: Promise<{ locale: string }>;
}) {
  const { locale } = await params;
  if (!isAppLocale(locale)) notFound();
  return (
    <RequirePermission
      permission={PERMISSIONS.insightsMlView}
      redirectTo={ROUTES.settingsProfile}
    >
      <ModelComparePage />
    </RequirePermission>
  );
}
