import type { Metadata } from "next";
import { getTranslations } from "next-intl/server";
import { notFound } from "next/navigation";

import { PERMISSIONS } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";
import { ModelEvaluationPage } from "@/features/insights/components/model-evaluation-page";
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
    namespace: "insights.scoring.evaluation",
  });
  return { title: t("title") };
}

// The evaluation report of one model version. Viewing needs `insights.ml.view`,
// like the registry it opens from.
export default async function SettingsMlModelEvaluationPage({
  params,
}: {
  params: Promise<{ locale: string; version: string }>;
}) {
  const { locale, version } = await params;
  if (!isAppLocale(locale)) notFound();
  return (
    <RequirePermission
      permission={PERMISSIONS.insightsMlView}
      redirectTo={ROUTES.settingsProfile}
    >
      <ModelEvaluationPage version={version} />
    </RequirePermission>
  );
}
