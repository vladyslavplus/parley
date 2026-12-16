import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import commonEn from "../../../../messages/en/common.json";
import crmEn from "../../../../messages/en/crm.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import tableEn from "../../../../messages/en/table.json";
import validationEn from "../../../../messages/en/validation.json";

const mockBackendJson = vi.fn();
let mockPermissions: { permission: string }[] = [];

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({
    data: {
      user: { timeZone: "UTC" },
      organization: { timeZone: "UTC", currency: "USD" },
      permissions: mockPermissions,
    },
  }),
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children }: { href: string; children: React.ReactNode }) => (
    <a href={href}>{children}</a>
  ),
  useRouter: () => ({ replace: vi.fn() }),
}));

const { OrdersPageView } = await import("./orders-page-view");

const PAGE = {
  items: [
    {
      id: "o1",
      contactId: "c1",
      contactName: "Ada Lovelace",
      externalRef: "INV-1001",
      orderedAt: "2026-03-05T10:00:00Z",
      totalAmount: 1234.5,
      currency: "USD",
      lineCount: 3,
      isCancellation: false,
      isCancelled: false,
      cancelledOrderId: null,
      source: "manual",
    },
    {
      id: "o2",
      contactId: "c2",
      contactName: "Grace Hopper",
      externalRef: "C-1002",
      orderedAt: "2026-03-06T10:00:00Z",
      totalAmount: -80,
      currency: "USD",
      lineCount: 1,
      isCancellation: true,
      isCancelled: false,
      cancelledOrderId: "o3",
      source: "manual",
    },
    {
      id: "o3",
      contactId: "c2",
      contactName: "Grace Hopper",
      externalRef: "WEB-2003",
      orderedAt: "2026-03-07T10:00:00Z",
      totalAmount: 240,
      currency: "USD",
      lineCount: 2,
      isCancellation: false,
      isCancelled: false,
      cancelledOrderId: null,
      source: "webhook",
    },
  ],
  nextCursor: null,
};

const SUMMARY = {
  orders: 1,
  cancellations: 1,
  netRevenue: 1154.5,
  customers: 2,
  currency: "USD",
};

function renderPage(client: QueryClient) {
  return render(
    <NuqsTestingAdapter>
      <QueryClientProvider client={client}>
        <NextIntlClientProvider
          locale="en"
          timeZone="UTC"
          messages={{
            common: commonEn,
            crm: crmEn,
            errors: errorsEn,
            forms: formsEn,
            table: tableEn,
            validation: validationEn,
          }}
        >
          <OrdersPageView />
        </NextIntlClientProvider>
      </QueryClientProvider>
    </NuqsTestingAdapter>,
  );
}

function newClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

beforeEach(() => {
  mockBackendJson.mockReset();
  mockBackendJson.mockImplementation((path: string) =>
    Promise.resolve(path === "/orders/summary" ? SUMMARY : PAGE),
  );
  mockPermissions = [{ permission: "orders.read" }];
});

afterEach(cleanup);

describe("orders page", () => {
  it("shows the rows and the summary and hides recording without orders.write", async () => {
    renderPage(newClient());

    expect(await screen.findByText("INV-1001")).toBeInTheDocument();
    expect(screen.getByText("$1,234.50")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ada Lovelace" })).toHaveAttribute(
      "href",
      "/app/contacts/c1",
    );
    expect(screen.getByText("$1,154.50")).toBeInTheDocument();
    expect(screen.getByText("Net revenue")).toBeInTheDocument();
    expect(screen.getByText("WEB-2003")).toBeInTheDocument();
    expect(screen.getByText(crmEn.orders.sources.webhook)).toBeInTheDocument();
    expect(mockBackendJson).toHaveBeenCalledWith(
      "/orders/summary",
      expect.any(Object),
    );
    expect(
      screen.queryByRole("button", { name: "Record order" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Cancel order INV-1001" }),
    ).not.toBeInTheDocument();
  });

  it("lists the webhook order source in the source filter", async () => {
    renderPage(newClient());

    expect(await screen.findByText("INV-1001")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: crmEn.filters.button }));
    fireEvent.click(
      screen.getByRole("button", { name: crmEn.orders.filters.source }),
    );
    expect(
      await screen.findByRole("option", {
        name: crmEn.orders.sources.webhook,
      }),
    ).toBeInTheDocument();
  });

  it("offers recording and cancelling to orders.write, never on cancellation rows", async () => {
    mockPermissions = [
      { permission: "orders.read" },
      { permission: "orders.write" },
    ];
    renderPage(newClient());

    expect(await screen.findByText("INV-1001")).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Record order" }),
    ).toBeInTheDocument();
    // The two active orders have a cancel action; the cancellation row does not.
    expect(
      screen.getAllByRole("button", { name: /^Cancel order / }),
    ).toHaveLength(2);
    expect(
      screen.getByRole("button", { name: "Cancel order INV-1001" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Cancel order WEB-2003" }),
    ).toBeInTheDocument();
  });
});
