import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../messages/en/campaigns.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";

const mocks = vi.hoisted(() => ({
  canManage: true,
  canSend: true,
  push: vi.fn(),
  copy: vi.fn(),
  cancel: vi.fn(),
  pause: vi.fn(),
  resume: vi.fn(),
  deleteDraft: vi.fn(),
  successToast: vi.fn(),
  errorToast: vi.fn(),
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: (permission: string) =>
    permission === "campaigns.manage" ? mocks.canManage : mocks.canSend,
}));

vi.mock("@/features/campaigns/hooks/use-campaign-lifecycle", () => ({
  useCampaignLifecycle: () => ({
    copy: mocks.copy,
    cancel: mocks.cancel,
    pause: mocks.pause,
    resume: mocks.resume,
    deleteDraft: mocks.deleteDraft,
  }),
}));

vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push: mocks.push }),
}));

vi.mock("@/lib/toasts", () => ({
  showSuccessToast: mocks.successToast,
  showErrorToast: mocks.errorToast,
}));

const { CampaignDraftActions, CampaignReadOnlyActions } =
  await import("@/features/campaigns/components/campaign-actions");

function renderWithMessages(ui: React.ReactNode) {
  return render(
    <NextIntlClientProvider
      locale="en"
      messages={{ campaigns: campaignsEn, errors: errorsEn, forms: formsEn }}
    >
      {ui}
    </NextIntlClientProvider>,
  );
}

beforeEach(() => {
  mocks.canManage = true;
  mocks.canSend = true;
  mocks.push.mockReset();
  mocks.copy.mockReset().mockResolvedValue({ id: "c-copy" });
  mocks.cancel.mockReset().mockResolvedValue({ id: "c-1" });
  mocks.pause.mockReset().mockResolvedValue({ id: "c-1" });
  mocks.resume.mockReset().mockResolvedValue({ id: "c-1" });
  mocks.deleteDraft.mockReset().mockResolvedValue(undefined);
  mocks.successToast.mockReset();
  mocks.errorToast.mockReset();
});

afterEach(cleanup);

describe("CampaignReadOnlyActions", () => {
  it("copies a campaign and opens the copy", async () => {
    renderWithMessages(
      <CampaignReadOnlyActions
        campaignId="c-1"
        campaignName="Spring offer"
        status="ready"
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "Copy campaign" }));

    await waitFor(() =>
      expect(mocks.copy).toHaveBeenCalledWith("c-1", expect.any(String)),
    );
    expect(mocks.successToast).toHaveBeenCalledWith(
      "Campaign copied. You can edit the copy now.",
    );
    expect(mocks.push).toHaveBeenCalledWith("/app/campaigns/c-copy");
  });

  it("cancels a ready campaign only after a destructive confirmation", async () => {
    renderWithMessages(
      <CampaignReadOnlyActions
        campaignId="c-1"
        campaignName="Spring offer"
        status="ready"
      />,
    );

    expect(
      screen.queryByRole("button", { name: "Pause sending" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Resume sending" }),
    ).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Cancel campaign" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(within(dialog).getByText(/will be cancelled/)).toBeInTheDocument();
    const confirm = within(dialog).getByRole("button", {
      name: "Cancel campaign",
    });
    expect(confirm.className).toContain("bg-destructive");
    fireEvent.click(confirm);

    await waitFor(() =>
      expect(mocks.cancel).toHaveBeenCalledWith("c-1", expect.any(String)),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("Campaign cancelled.");
  });

  it("pauses a sending campaign after a non-destructive confirmation", async () => {
    renderWithMessages(
      <CampaignReadOnlyActions
        campaignId="c-1"
        campaignName="Spring offer"
        status="sending"
      />,
    );

    expect(
      screen.queryByRole("button", { name: "Cancel campaign" }),
    ).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Pause sending" }));
    const dialog = await screen.findByRole("alertdialog");
    const confirm = within(dialog).getByRole("button", {
      name: "Pause sending",
    });
    expect(confirm.className).toContain("bg-primary");
    expect(confirm.className).not.toContain("bg-destructive");
    fireEvent.click(confirm);

    await waitFor(() =>
      expect(mocks.pause).toHaveBeenCalledWith("c-1", expect.any(String)),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("Sending paused.");
  });

  it("resumes a paused campaign after a non-destructive confirmation", async () => {
    renderWithMessages(
      <CampaignReadOnlyActions
        campaignId="c-1"
        campaignName="Spring offer"
        status="paused"
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "Resume sending" }));
    const dialog = await screen.findByRole("alertdialog");
    const confirm = within(dialog).getByRole("button", {
      name: "Resume sending",
    });
    expect(confirm.className).toContain("bg-primary");
    fireEvent.click(confirm);

    await waitFor(() =>
      expect(mocks.resume).toHaveBeenCalledWith("c-1", expect.any(String)),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("Sending resumed.");
  });

  it("hides every action the user has no permission for", () => {
    mocks.canManage = false;
    mocks.canSend = false;
    const { container } = renderWithMessages(
      <CampaignReadOnlyActions
        campaignId="c-1"
        campaignName="Spring offer"
        status="sending"
      />,
    );

    expect(container).toBeEmptyDOMElement();
  });
});

describe("CampaignDraftActions", () => {
  it("deletes a draft after flushing and confirming, then opens the list", async () => {
    const flush = vi.fn().mockResolvedValue(undefined);
    const onSettled = vi.fn();
    renderWithMessages(
      <CampaignDraftActions
        campaignId="c-1"
        campaignName="Draft one"
        flush={flush}
        onSettled={onSettled}
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "Delete draft" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(
      within(dialog).getByText(/will be permanently deleted/),
    ).toBeInTheDocument();
    fireEvent.click(
      within(dialog).getByRole("button", { name: "Delete draft" }),
    );

    await waitFor(() => expect(mocks.deleteDraft).toHaveBeenCalledWith("c-1"));
    expect(flush).toHaveBeenCalled();
    expect(onSettled).toHaveBeenCalled();
    expect(mocks.push).toHaveBeenCalledWith("/app/campaigns");
    expect(mocks.successToast).toHaveBeenCalledWith("Draft deleted.");
  });

  it("flushes a draft before copying it and opens the copy", async () => {
    const flush = vi.fn().mockResolvedValue(undefined);
    const onSettled = vi.fn();
    renderWithMessages(
      <CampaignDraftActions
        campaignId="c-1"
        campaignName="Draft one"
        flush={flush}
        onSettled={onSettled}
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "Copy campaign" }));

    await waitFor(() =>
      expect(mocks.copy).toHaveBeenCalledWith("c-1", expect.any(String)),
    );
    expect(flush).toHaveBeenCalled();
    expect(onSettled).toHaveBeenCalled();
    expect(mocks.push).toHaveBeenCalledWith("/app/campaigns/c-copy");
    expect(mocks.successToast).toHaveBeenCalledWith(
      "Campaign copied. You can edit the copy now.",
    );
  });
});
