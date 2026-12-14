import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import commonEn from "../../../../messages/en/common.json";
import crmEn from "../../../../messages/en/crm.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import { BACKEND_PATHS } from "@/constants/routes";
import type { Order } from "@/features/orders/types";

const mockBackendJson = vi.fn();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

const { CancelOrderDialog } = await import("./cancel-order-dialog");

const ORDER = {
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
} as Order;

function renderDialog(client: QueryClient) {
  return render(
    <QueryClientProvider client={client}>
      <NextIntlClientProvider
        locale="en"
        timeZone="UTC"
        messages={{
          common: commonEn,
          crm: crmEn,
          errors: errorsEn,
          forms: formsEn,
        }}
      >
        <CancelOrderDialog order={ORDER} open onOpenChange={vi.fn()} />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

beforeEach(() => {
  mockBackendJson.mockReset();
  mockBackendJson.mockResolvedValue({ id: "o2" });
});

afterEach(cleanup);

describe("cancel order dialog", () => {
  it("names the invoice and amount, then posts the cancellation with an Idempotency-Key", async () => {
    renderDialog(
      new QueryClient({ defaultOptions: { queries: { retry: false } } }),
    );

    expect(screen.getByRole("alertdialog")).toBeInTheDocument();
    expect(screen.getByText(/INV-1001/)).toBeInTheDocument();
    expect(screen.getByText(/\$1,234\.50/)).toBeInTheDocument();
    // Escape and outside clicks do not dismiss it, so focus starts on Keep.
    expect(screen.getByRole("button", { name: "Keep order" })).toHaveFocus();

    fireEvent.click(screen.getByRole("button", { name: "Cancel order" }));

    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        BACKEND_PATHS.orderCancel,
        expect.objectContaining({
          method: "POST",
          headers: { "Idempotency-Key": expect.any(String) },
        }),
        { id: "o1" },
      ),
    );
  });
});
