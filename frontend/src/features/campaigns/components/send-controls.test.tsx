import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../messages/en/campaigns.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import hintsEn from "../../../../messages/en/hints.json";
import { apiErrorFromProblem } from "@/lib/errors";

const mocks = vi.hoisted(() => ({
  schedule: vi.fn(),
  canSend: true,
  successToast: vi.fn(),
  errorToast: vi.fn(),
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: () => mocks.canSend,
}));

vi.mock("@/features/campaigns/hooks/use-campaign-lifecycle", () => ({
  useCampaignLifecycle: () => ({ schedule: mocks.schedule }),
}));

vi.mock("@/features/campaigns/hooks/use-campaign-api", () => ({
  useCampaignReview: () => ({
    data: { treatment: { targetedCount: "10" } },
    isPending: false,
    isError: false,
  }),
}));

vi.mock("@/features/campaigns/hooks/use-campaign-delivery", () => ({
  useCampaignSending: () => ({
    start: vi.fn(),
    sendTest: vi.fn(),
  }),
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({
    data: { user: { timeZone: "UTC" }, organization: { timeZone: "UTC" } },
  }),
}));

vi.mock("@/lib/toasts", () => ({
  showSuccessToast: mocks.successToast,
  showErrorToast: mocks.errorToast,
}));

const { SendControls } =
  await import("@/features/campaigns/components/send-controls");

function renderControls(scheduledAt: string | null) {
  return render(
    <NextIntlClientProvider
      locale="en"
      timeZone="UTC"
      messages={{
        campaigns: campaignsEn,
        errors: errorsEn,
        forms: formsEn,
        hints: hintsEn,
      }}
    >
      <SendControls campaignId="c-1" status="ready" scheduledAt={scheduledAt} />
    </NextIntlClientProvider>,
  );
}

beforeEach(() => {
  mocks.canSend = true;
  mocks.schedule.mockReset().mockResolvedValue({ id: "c-1" });
  mocks.successToast.mockReset();
  mocks.errorToast.mockReset();
});

afterEach(cleanup);

describe("SendControls schedule", () => {
  it("schedules a ready campaign from the local date and time in the user's timezone", async () => {
    renderControls(null);

    const input = screen.getByLabelText("Send date and time (UTC)");
    expect(input).toHaveValue("");
    const button = screen.getByRole("button", { name: "Schedule send" });
    expect(button).toBeDisabled();

    fireEvent.change(input, { target: { value: "2026-12-20T10:00" } });
    expect(button).toBeEnabled();
    fireEvent.click(button);

    await waitFor(() =>
      expect(mocks.schedule).toHaveBeenCalledWith(
        "c-1",
        "2026-12-20T10:00:00.000Z",
      ),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("Campaign scheduled.");
  });

  it("shows the planned send time and lets the user update or clear it", async () => {
    renderControls("2026-12-20T10:00:00.000Z");

    expect(screen.getByText(/^Scheduled for /)).toBeInTheDocument();
    const input = screen.getByLabelText("Send date and time (UTC)");
    expect(input).toHaveValue("2026-12-20T10:00");
    expect(
      screen.getByRole("button", { name: "Update schedule" }),
    ).toBeEnabled();

    fireEvent.change(input, { target: { value: "2026-12-21T09:30" } });
    fireEvent.click(screen.getByRole("button", { name: "Update schedule" }));
    await waitFor(() =>
      expect(mocks.schedule).toHaveBeenCalledWith(
        "c-1",
        "2026-12-21T09:30:00.000Z",
      ),
    );

    mocks.schedule.mockClear();
    fireEvent.click(screen.getByRole("button", { name: "Clear schedule" }));
    await waitFor(() =>
      expect(mocks.schedule).toHaveBeenCalledWith("c-1", null),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("Schedule cleared.");
  });

  it("shows the localized server validation error inline", async () => {
    mocks.schedule.mockRejectedValue(
      apiErrorFromProblem(400, {
        code: "campaigns.campaign.scheduled_at_in_past",
        detail: "Scheduled time must be in the future.",
      }),
    );
    renderControls(null);

    fireEvent.change(screen.getByLabelText("Send date and time (UTC)"), {
      target: { value: "2020-01-01T10:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Schedule send" }));

    expect(
      await screen.findByText("Scheduled time must be in the future."),
    ).toBeInTheDocument();
  });
});
