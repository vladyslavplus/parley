import { cleanup, render, screen } from "@testing-library/react";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, describe, expect, it, vi } from "vitest";

vi.mock("next-intl", () => ({
  useLocale: () => "en",
  useTranslations: () => (key: string) => key,
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({ children, href }: { children: React.ReactNode; href: string }) => (
    <a href={href}>{children}</a>
  ),
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: () => true,
}));

vi.mock("@/features/campaigns/hooks/use-campaign-api", () => ({
  useCampaigns: () => ({
    isPending: false,
    isFetching: false,
    isError: false,
    data: {
      items: [
        {
          id: "campaign-1",
          name: "Value wave",
          templateId: "template-1",
          segmentId: null,
          status: "draft",
          holdoutShareBps: 1000,
          targetingMode: "top_expected_value",
          targetingShareBps: 2000,
          createdAt: "2026-12-01T10:00:00Z",
          startedAt: null,
        },
      ],
      nextCursor: null,
    },
  }),
}));

const { CampaignsList } =
  await import("@/features/campaigns/components/campaigns-list");

afterEach(cleanup);

describe("CampaignsList targeting mode", () => {
  it("labels a top expected value campaign", () => {
    render(
      <NuqsTestingAdapter>
        <CampaignsList />
      </NuqsTestingAdapter>,
    );

    expect(screen.getByText("Value wave")).toBeInTheDocument();
    expect(screen.getByText("topExpectedValue")).toBeInTheDocument();
  });
});
