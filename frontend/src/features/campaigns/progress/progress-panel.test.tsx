import { cleanup, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../messages/en/campaigns.json";
import errorsEn from "../../../../messages/en/errors.json";
import hintsEn from "../../../../messages/en/hints.json";

vi.mock("@/features/campaigns/hooks/use-campaign-delivery", () => ({
  useCampaignProgress: () => ({
    data: {
      total: 10,
      queued: 2,
      sent: 5,
      failed: 0,
      unknown: 0,
      suppressed: 0,
    },
    isError: false,
  }),
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({
    data: { user: { timeZone: "UTC" }, organization: { timeZone: "UTC" } },
  }),
}));

const { ProgressPanel } =
  await import("@/features/campaigns/progress/progress-panel");

function renderPanel(status: string, pausedAt: string | null = null) {
  return render(
    <NextIntlClientProvider
      locale="en"
      timeZone="UTC"
      messages={{ campaigns: campaignsEn, errors: errorsEn, hints: hintsEn }}
    >
      <ProgressPanel campaignId="c-1" status={status} pausedAt={pausedAt} />
    </NextIntlClientProvider>,
  );
}

afterEach(cleanup);

describe("ProgressPanel delivery status", () => {
  it("shows the paused copy and timestamp instead of a finished state", () => {
    renderPanel("paused", "2026-12-18T12:00:00Z");

    expect(screen.getByText("Sending is paused.")).toBeInTheDocument();
    expect(screen.getByText(/Paused on /)).toBeInTheDocument();
    expect(screen.queryByText("Sending has finished.")).not.toBeInTheDocument();
  });

  it.each([
    ["sending", "Sending is in progress. This page updates on its own."],
    ["completed", "Sending has finished."],
    ["failed", "Sending failed."],
    ["cancelled", "Sending was cancelled."],
  ])("shows the %s status copy", (status, copy) => {
    renderPanel(status);

    expect(screen.getByText(copy)).toBeInTheDocument();
  });
});
