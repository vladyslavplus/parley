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
import tableEn from "../../../../messages/en/table.json";
import validationEn from "../../../../messages/en/validation.json";
import { ERROR_CODES } from "@/constants/error-codes";
import { queryKeys } from "@/constants/query-keys";
import { ApiError } from "@/lib/errors";

const mockBackendJson = vi.fn();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({
    data: {
      user: { timeZone: "UTC" },
      organization: { timeZone: "UTC", currency: "USD" },
      permissions: [],
    },
  }),
}));

const { RecordOrderDialog } = await import("./record-order-dialog");

function renderDialog(client: QueryClient, onOpenChange = vi.fn()) {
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
          table: tableEn,
          validation: validationEn,
        }}
      >
        <RecordOrderDialog open onOpenChange={onOpenChange} contactId="c1" />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

function newClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

function fillRequiredFields() {
  fireEvent.change(screen.getByLabelText(/^total/i), {
    target: { value: "42.5" },
  });
}

function submit() {
  fireEvent.click(screen.getByRole("button", { name: "Record order" }));
}

function sentKeys(): string[] {
  return mockBackendJson.mock.calls.map(
    (call) =>
      (call[1] as { headers: Record<string, string> }).headers[
        "Idempotency-Key"
      ],
  );
}

beforeEach(() => {
  mockBackendJson.mockReset();
  mockBackendJson.mockResolvedValue({ id: "o9" });
});

afterEach(cleanup);

describe("record order dialog", () => {
  it("posts the order with an Idempotency-Key and refreshes the affected caches", async () => {
    const client = newClient();
    const invalidate = vi.spyOn(client, "invalidateQueries");
    renderDialog(client);

    expect(screen.getByRole("button", { name: "Record order" })).toBeDisabled();
    fillRequiredFields();
    submit();

    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        "/orders",
        expect.objectContaining({
          method: "POST",
          body: expect.objectContaining({
            contactId: "c1",
            totalAmount: 42.5,
            lineCount: 1,
            externalRef: null,
            orderedAt: expect.stringMatching(/Z$/),
          }),
          headers: { "Idempotency-Key": expect.any(String) },
        }),
      ),
    );
    await waitFor(() =>
      expect(invalidate).toHaveBeenCalledWith({
        queryKey: queryKeys.ordersAll(),
      }),
    );
    expect(invalidate).toHaveBeenCalledWith({
      queryKey: queryKeys.contactsAll(),
    });
    expect(invalidate).toHaveBeenCalledWith({
      queryKey: queryKeys.activitiesAll(),
    });
  });

  it("retries an unanswered body with its key, starts a new key once the body is edited", async () => {
    const lostAnswer = () =>
      Promise.reject(
        new ApiError({
          kind: "server",
          status: 500,
          code: null,
          detail: null,
          traceId: null,
          fieldErrors: {},
        }),
      );
    mockBackendJson
      .mockImplementationOnce(lostAnswer)
      .mockImplementationOnce(lostAnswer)
      .mockRejectedValueOnce(
        new ApiError({
          kind: "validation",
          status: 409,
          code: ERROR_CODES.orderExternalRefTaken,
          detail: "This invoice number is already used.",
          traceId: null,
          fieldErrors: {},
        }),
      );
    renderDialog(newClient());
    const invoice = screen.getByLabelText(/invoice number/i);
    const submitButton = () =>
      screen.getByRole("button", { name: "Record order" });

    fillRequiredFields();
    fireEvent.change(invoice, { target: { value: "INV-1001" } });
    submit();
    await waitFor(() => expect(submitButton()).toBeEnabled());
    // Same body after a 5xx: the attempt keeps its key.
    submit();
    await waitFor(() => expect(mockBackendJson).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(submitButton()).toBeEnabled());

    // Edited body: a new attempt, so a new key; the server answer is mapped.
    fireEvent.change(invoice, { target: { value: "INV-1002" } });
    submit();

    expect(
      await screen.findByText("This invoice number is already used."),
    ).toBeInTheDocument();
    const [first, retry, edited] = sentKeys();
    expect(retry).toBe(first);
    expect(edited).not.toBe(first);
  });
});
