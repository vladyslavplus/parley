import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../messages/en/campaigns.json";
import commonEn from "../../../../messages/en/common.json";
import crmEn from "../../../../messages/en/crm.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import tableEn from "../../../../messages/en/table.json";
import validationEn from "../../../../messages/en/validation.json";
import type { Suppression } from "@/features/campaigns/types";
import { ApiError } from "@/lib/errors";

const mocks = vi.hoisted(() => ({
  canManage: true,
  create: vi.fn(),
  remove: vi.fn(),
  successToast: vi.fn(),
  errorToast: vi.fn(),
  query: vi.fn(),
  rows: [] as Suppression[],
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: (permission: string) =>
    permission === "campaigns.manage" ? mocks.canManage : true,
}));

vi.mock("@/features/campaigns/hooks/use-suppressions", () => ({
  useSuppressions: (params: unknown) => {
    mocks.query(params);
    return {
      isPending: false,
      isFetching: false,
      isError: false,
      refetch: vi.fn(),
      data: { items: mocks.rows, nextCursor: null },
    };
  },
  useSuppressionMutations: () => ({
    create: mocks.create,
    remove: mocks.remove,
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

vi.mock("@/i18n/navigation", () => ({
  Link: ({
    children,
    href,
    ...props
  }: AnchorHTMLAttributes<HTMLAnchorElement> & {
    children?: ReactNode;
    href: string;
  }) => (
    <a href={href} {...props}>
      {children}
    </a>
  ),
}));

const { SuppressionsPanel } = await import("./suppressions-panel");

function row(overrides: Partial<Suppression> = {}): Suppression {
  return {
    id: "s1",
    contactId: null,
    email: "ada@example.com",
    reason: "manual",
    suppressedAt: "2026-12-01T10:00:00Z",
    ...overrides,
  };
}

function renderPanel() {
  return render(
    <NuqsTestingAdapter>
      <NextIntlClientProvider
        locale="en"
        timeZone="UTC"
        messages={{
          campaigns: campaignsEn,
          common: commonEn,
          crm: crmEn,
          errors: errorsEn,
          forms: formsEn,
          table: tableEn,
          validation: validationEn,
        }}
      >
        <SuppressionsPanel />
      </NextIntlClientProvider>
    </NuqsTestingAdapter>,
  );
}

beforeEach(() => {
  mocks.canManage = true;
  mocks.rows = [row()];
  mocks.query.mockReset();
  mocks.create
    .mockReset()
    .mockImplementation((address: string) =>
      Promise.resolve(row({ id: "s-new", email: address })),
    );
  mocks.remove.mockReset().mockResolvedValue(undefined);
  mocks.successToast.mockReset();
  mocks.errorToast.mockReset();
});

afterEach(cleanup);

describe("SuppressionsPanel", () => {
  it("renders rows and links only addresses that match a live contact", () => {
    mocks.rows = [
      row({
        id: "s1",
        contactId: "contact-1",
        email: "ada@example.com",
        reason: "unsubscribed",
      }),
      row({
        id: "s2",
        email: "grace@example.com",
        reason: "hard_bounce",
      }),
    ];
    renderPanel();

    expect(mocks.query).toHaveBeenCalledWith(
      expect.objectContaining({ sort: "suppressed_at", order: "desc" }),
    );
    expect(
      screen.getByRole("link", { name: "ada@example.com" }),
    ).toHaveAttribute("href", "/app/contacts/contact-1");
    expect(
      screen.queryByRole("link", { name: "grace@example.com" }),
    ).not.toBeInTheDocument();
    expect(screen.getByText("grace@example.com")).toBeInTheDocument();
    expect(
      screen.getByText(campaignsEn.suppressions.reasons.unsubscribed),
    ).toBeInTheDocument();
    expect(
      screen.getByText(campaignsEn.suppressions.reasons.hard_bounce),
    ).toBeInTheDocument();
  });

  it("sorts by email when its column header is clicked", async () => {
    renderPanel();

    fireEvent.click(screen.getByRole("button", { name: "Email" }));

    await waitFor(() =>
      expect(mocks.query).toHaveBeenLastCalledWith(
        expect.objectContaining({ sort: "email" }),
      ),
    );
  });

  it("filters by reason from the shared filters menu", async () => {
    renderPanel();

    fireEvent.click(screen.getByRole("button", { name: crmEn.filters.button }));
    fireEvent.click(
      screen.getByRole("button", {
        name: campaignsEn.suppressions.filters.reason,
      }),
    );
    fireEvent.click(
      await screen.findByRole("option", {
        name: campaignsEn.suppressions.reasons.hard_bounce,
      }),
    );

    await waitFor(() =>
      expect(mocks.query).toHaveBeenLastCalledWith(
        expect.objectContaining({ reason: "hard_bounce" }),
      ),
    );
  });

  it("validates and submits a new suppression with an Idempotency-Key", async () => {
    renderPanel();

    fireEvent.click(
      screen.getByRole("button", {
        name: campaignsEn.suppressions.add.button,
      }),
    );
    const dialog = await screen.findByRole("dialog");
    const input = within(dialog).getByLabelText(/Email address/);
    const save = within(dialog).getByRole("button", {
      name: campaignsEn.suppressions.add.submit,
    });
    expect(save).toBeDisabled();

    fireEvent.change(input, { target: { value: "not-an-email" } });
    await waitFor(() => expect(save).toBeEnabled());
    fireEvent.click(save);
    expect(
      await within(dialog).findByText(validationEn.email),
    ).toBeInTheDocument();
    expect(mocks.create).not.toHaveBeenCalled();

    fireEvent.change(input, { target: { value: "ada@example.com" } });
    await waitFor(() => expect(save).toBeEnabled());
    fireEvent.click(save);

    await waitFor(() =>
      expect(mocks.create).toHaveBeenCalledWith(
        "ada@example.com",
        expect.any(String),
      ),
    );
    expect(mocks.successToast).toHaveBeenCalledWith(
      campaignsEn.suppressions.add.created.replace(
        "{email}",
        "ada@example.com",
      ),
    );
    await waitFor(() =>
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
    );
  });

  it("shows the server detail when adding a suppression is rejected", async () => {
    mocks.create.mockRejectedValueOnce(
      new ApiError({
        kind: "conflict",
        status: 409,
        code: "campaigns.suppression.already_exists",
        detail: "This address is already suppressed.",
        traceId: null,
        fieldErrors: {},
      }),
    );
    renderPanel();

    fireEvent.click(
      screen.getByRole("button", {
        name: campaignsEn.suppressions.add.button,
      }),
    );
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText(/Email address/), {
      target: { value: "ada@example.com" },
    });
    fireEvent.click(
      within(dialog).getByRole("button", {
        name: campaignsEn.suppressions.add.submit,
      }),
    );

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "This address is already suppressed.",
    );
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("removes a suppression only after the destructive confirmation", async () => {
    renderPanel();

    fireEvent.click(
      screen.getByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: ada@example.com`,
      }),
    );
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent("ada@example.com");
    fireEvent.click(
      within(dialog).getByRole("button", {
        name: campaignsEn.suppressions.confirmRemove.confirm,
      }),
    );

    await waitFor(() => expect(mocks.remove).toHaveBeenCalledWith("s1"));
    expect(mocks.successToast).toHaveBeenCalledWith(
      campaignsEn.suppressions.removedToast.replace(
        "{email}",
        "ada@example.com",
      ),
    );
    await waitFor(() =>
      expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument(),
    );
  });

  it("shows the remove action only for manual and hard bounce suppressions", () => {
    mocks.canManage = true;
    mocks.rows = [
      row({
        id: "s1",
        email: "unsubscribed@example.com",
        reason: "unsubscribed",
      }),
      row({ id: "s2", email: "complaint@example.com", reason: "complaint" }),
      row({ id: "s3", email: "manual@example.com", reason: "manual" }),
      row({
        id: "s4",
        email: "bounce@example.com",
        reason: "hard_bounce",
      }),
    ];
    renderPanel();

    expect(
      screen.queryByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: unsubscribed@example.com`,
      }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: complaint@example.com`,
      }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: manual@example.com`,
      }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: bounce@example.com`,
      }),
    ).toBeInTheDocument();
  });

  it("hides management actions when the user cannot manage campaigns", () => {
    mocks.canManage = false;
    renderPanel();

    expect(
      screen.queryByRole("button", {
        name: campaignsEn.suppressions.add.button,
      }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: `${campaignsEn.suppressions.removeAction}: ada@example.com`,
      }),
    ).not.toBeInTheDocument();
    expect(screen.getByText("ada@example.com")).toBeInTheDocument();
  });
});
