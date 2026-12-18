import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const mocks = vi.hoisted(() => ({
  canManage: true,
  push: vi.fn(),
  copy: vi.fn(),
  deleteDraft: vi.fn(),
  successToast: vi.fn(),
  errorToast: vi.fn(),
  rows: [] as Array<Record<string, unknown>>,
}));

vi.mock("next-intl", () => ({
  useLocale: () => "en",
  useTranslations: () => (key: string, values?: Record<string, unknown>) =>
    values && "date" in values ? `${key}:${String(values.date)}` : key,
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({ children, href }: { children: React.ReactNode; href: string }) => (
    <a href={href}>{children}</a>
  ),
  useRouter: () => ({ push: mocks.push }),
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: () => mocks.canManage,
}));

vi.mock("@/features/campaigns/hooks/use-campaign-lifecycle", () => ({
  useCampaignLifecycle: () => ({
    copy: mocks.copy,
    deleteDraft: mocks.deleteDraft,
  }),
}));

vi.mock("@/lib/toasts", () => ({
  showSuccessToast: mocks.successToast,
  showErrorToast: mocks.errorToast,
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({
    data: { user: { timeZone: "UTC" }, organization: { timeZone: "UTC" } },
  }),
}));

vi.mock("@/features/campaigns/hooks/use-campaign-api", () => ({
  useCampaigns: () => ({
    isPending: false,
    isFetching: false,
    isError: false,
    data: {
      items: mocks.rows,
      nextCursor: null,
    },
  }),
}));

const { CampaignsList } =
  await import("@/features/campaigns/components/campaigns-list");

function row(overrides: Record<string, unknown> = {}) {
  return {
    id: "campaign-1",
    name: "Value wave",
    templateId: "template-1",
    segmentId: null,
    status: "draft",
    holdoutShareBps: 1000,
    targetingMode: "top_expected_value",
    targetingShareBps: 2000,
    createdAt: "2026-12-01T10:00:00Z",
    scheduledAt: null,
    pausedAt: null,
    startedAt: null,
    ...overrides,
  };
}

function renderList() {
  return render(
    <NuqsTestingAdapter>
      <CampaignsList />
    </NuqsTestingAdapter>,
  );
}

beforeEach(() => {
  mocks.canManage = true;
  mocks.push.mockReset();
  mocks.copy.mockReset().mockResolvedValue({ id: "campaign-copy" });
  mocks.deleteDraft.mockReset().mockResolvedValue(undefined);
  mocks.successToast.mockReset();
  mocks.errorToast.mockReset();
  mocks.rows = [row()];
});

afterEach(cleanup);

describe("CampaignsList", () => {
  it("labels a top expected value campaign", () => {
    renderList();

    expect(screen.getByText("Value wave")).toBeInTheDocument();
    expect(screen.getByText("topExpectedValue")).toBeInTheDocument();
  });

  it("shows the scheduled send time of a ready campaign in the started column", () => {
    mocks.rows = [
      row({
        id: "campaign-scheduled",
        status: "ready",
        scheduledAt: "2026-12-20T10:00:00Z",
      }),
    ];
    renderList();

    expect(screen.getByText(/^scheduledFor:/)).toBeInTheDocument();
  });

  it("copies a campaign from the row action without opening the row", async () => {
    renderList();

    fireEvent.click(screen.getByRole("button", { name: "copy: Value wave" }));

    await waitFor(() =>
      expect(mocks.copy).toHaveBeenCalledWith("campaign-1", expect.any(String)),
    );
    expect(mocks.push).toHaveBeenCalledTimes(1);
    expect(mocks.push).toHaveBeenCalledWith("/app/campaigns/campaign-copy");
    expect(mocks.successToast).toHaveBeenCalledWith("copyToast");
  });

  it("deletes a draft only after the destructive confirmation", async () => {
    renderList();

    fireEvent.click(
      screen.getByRole("button", { name: "deleteDraft: Value wave" }),
    );
    const dialog = await screen.findByRole("alertdialog");
    fireEvent.click(
      within(dialog).getByRole("button", { name: "deleteDraft" }),
    );

    await waitFor(() =>
      expect(mocks.deleteDraft).toHaveBeenCalledWith("campaign-1"),
    );
    expect(mocks.successToast).toHaveBeenCalledWith("draftDeletedToast");
  });

  it("offers no delete action for a campaign that is no longer a draft", () => {
    mocks.rows = [row({ status: "ready" })];
    renderList();

    expect(
      screen.queryByRole("button", { name: "deleteDraft: Value wave" }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "copy: Value wave" }),
    ).toBeInTheDocument();
  });

  it("hides row actions when the user cannot manage campaigns", () => {
    mocks.canManage = false;
    renderList();

    expect(
      screen.queryByRole("button", { name: "copy: Value wave" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "deleteDraft: Value wave" }),
    ).not.toBeInTheDocument();
  });
});
