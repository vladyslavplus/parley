import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import crmEn from "../../../../messages/en/crm.json";
import tableEn from "../../../../messages/en/table.json";

const mockBackendJson = vi.fn();
vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

vi.mock("@/features/session/components/can", () => ({
  Can: ({ children }: { children: React.ReactNode }) => children,
  useCan: () => true,
}));

vi.mock("@/features/deals/components/deal-quick-create-dialog", () => ({
  DealQuickCreateDialog: () => null,
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({ children, href }: { children: React.ReactNode; href: string }) => (
    <a href={href}>{children}</a>
  ),
  useRouter: () => ({ push: vi.fn() }),
}));

const { RecordDealsPanel } = await import("./record-deals-panel");

const PAGE = {
  items: [
    {
      id: "d1",
      title: "Annual subscription",
      stageName: "Negotiation",
      status: "open",
      amount: 1234.5,
      currency: "USD",
      ownerDisplayName: "Olena Hryb",
      ownerEmail: null,
      contactId: "c1",
      companyId: null,
    },
  ],
  nextCursor: null,
};

function renderPanel(client: QueryClient) {
  return render(
    <NuqsTestingAdapter>
      <QueryClientProvider client={client}>
        <NextIntlClientProvider
          locale="en"
          messages={{ crm: crmEn, table: tableEn }}
          timeZone="UTC"
        >
          <RecordDealsPanel
            subject={{ kind: "contact", id: "c1", name: "Ada" }}
          />
        </NextIntlClientProvider>
      </QueryClientProvider>
    </NuqsTestingAdapter>,
  );
}

beforeEach(() => {
  mockBackendJson.mockReset();
  mockBackendJson.mockResolvedValue(PAGE);
});

afterEach(cleanup);

describe("record deals panel", () => {
  it("lists only the deals of the contact record", async () => {
    renderPanel(
      new QueryClient({ defaultOptions: { queries: { retry: false } } }),
    );

    expect(await screen.findByText("Annual subscription")).toBeInTheDocument();
    expect(mockBackendJson).toHaveBeenCalledWith(
      "/deals",
      expect.objectContaining({
        query: expect.objectContaining({
          contactId: "c1",
          companyId: undefined,
          sort: "created",
          order: "desc",
        }),
      }),
    );
  });
});
