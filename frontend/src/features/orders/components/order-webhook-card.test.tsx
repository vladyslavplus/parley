import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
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

import commonEn from "../../../../messages/en/common.json";
import crmEn from "../../../../messages/en/crm.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import { BACKEND_PATHS } from "@/constants/routes";
import type {
  OrderWebhookConfig,
  OrderWebhookSecret,
} from "@/features/orders/types";

const mockBackendJson = vi.fn();
const mockBackendVoid = vi.fn();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
  backendVoid: (...args: unknown[]) => mockBackendVoid(...args),
}));
vi.mock("@/lib/toasts", () => ({
  showErrorToast: vi.fn(),
  showSuccessToast: vi.fn(),
}));

const { OrderWebhookCard } = await import("./order-webhook-card");

const UNCONFIGURED: OrderWebhookConfig = {
  configured: false,
  enabled: false,
  organizationId: "00000000-0000-0000-0000-000000000001",
  endpointPath: "webhooks/orders/00000000-0000-0000-0000-000000000001",
  secretPrefix: null,
  secretRotatedAt: null,
  lastReceivedAt: null,
  timestampHeader: "X-Parley-Timestamp",
  signatureHeader: "X-Parley-Signature",
  replayWindowSeconds: 300,
};

let current: OrderWebhookConfig = UNCONFIGURED;
let rotations = 0;

function renderCard() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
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
        <OrderWebhookCard />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

beforeEach(() => {
  current = UNCONFIGURED;
  rotations = 0;
  mockBackendJson.mockReset();
  mockBackendVoid.mockReset();
  mockBackendJson.mockImplementation(
    (
      path: string,
      request: { method?: string; body?: { enabled?: boolean } },
    ) => {
      if (
        path === BACKEND_PATHS.orderWebhookRotate &&
        request.method === "POST"
      ) {
        rotations += 1;
        const signingSecret = `whsec_secret_${rotations}`;
        const config: OrderWebhookConfig = {
          ...UNCONFIGURED,
          configured: true,
          enabled: true,
          secretPrefix: "whsec_test",
          secretRotatedAt: "2026-12-15T10:00:00Z",
        };
        current = config;
        const result: OrderWebhookSecret = { config, signingSecret };
        return Promise.resolve(result);
      }
      if (path === BACKEND_PATHS.orderWebhook && request.method === "PUT") {
        current = { ...current, enabled: request.body?.enabled ?? false };
        return Promise.resolve(current);
      }
      if (path === BACKEND_PATHS.orderWebhook && request.method === "GET") {
        return Promise.resolve(current);
      }
      return Promise.resolve(current);
    },
  );
  mockBackendVoid.mockImplementation(
    (path: string, request: { method?: string }) => {
      if (path === BACKEND_PATHS.orderWebhook && request.method === "DELETE") {
        current = UNCONFIGURED;
      }
      return Promise.resolve();
    },
  );
});

afterEach(cleanup);

describe("order webhook card", () => {
  it("generates a one-time secret, toggles the switch, rotates and removes the webhook", async () => {
    renderCard();

    fireEvent.click(
      await screen.findByRole("button", {
        name: crmEn.orderWebhook.generate,
      }),
    );

    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        BACKEND_PATHS.orderWebhookRotate,
        expect.objectContaining({ method: "POST" }),
      ),
    );
    const rotateRequest = mockBackendJson.mock.calls.find(
      ([path]) => path === BACKEND_PATHS.orderWebhookRotate,
    )?.[1] as { method?: string; headers?: unknown };
    expect(rotateRequest.method).toBe("POST");
    expect(rotateRequest.headers).toBeUndefined();
    expect(await screen.findByText("whsec_secret_1")).toBeInTheDocument();
    expect(
      screen.getByText(crmEn.orderWebhook.oneTimeTitle),
    ).toBeInTheDocument();
    expect(
      screen.getByText(`POST /${UNCONFIGURED.endpointPath}`),
    ).toBeInTheDocument();

    fireEvent.click(
      screen.getByRole("button", { name: crmEn.orderWebhook.dismiss }),
    );
    await waitFor(() =>
      expect(screen.queryByText("whsec_secret_1")).not.toBeInTheDocument(),
    );
    expect(
      screen.queryByText(crmEn.orderWebhook.oneTimeTitle),
    ).not.toBeInTheDocument();

    const toggle = await screen.findByRole("switch", {
      name: crmEn.orderWebhook.enabledLabel,
    });
    expect(toggle).toHaveAttribute("aria-checked", "true");
    fireEvent.click(toggle);
    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        BACKEND_PATHS.orderWebhook,
        expect.objectContaining({ method: "PUT", body: { enabled: false } }),
      ),
    );
    await waitFor(() =>
      expect(
        screen.getByRole("switch", { name: crmEn.orderWebhook.enabledLabel }),
      ).toHaveAttribute("aria-checked", "false"),
    );

    fireEvent.click(
      screen.getByRole("button", { name: crmEn.orderWebhook.rotate }),
    );
    const rotateDialog = screen.getByRole("alertdialog");
    expect(rotateDialog).toHaveTextContent(
      crmEn.orderWebhook.rotateDescription,
    );
    fireEvent.click(
      within(rotateDialog).getByRole("button", {
        name: crmEn.orderWebhook.rotateConfirm,
      }),
    );
    expect(await screen.findByText("whsec_secret_2")).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument(),
    );

    fireEvent.click(
      screen.getByRole("button", { name: crmEn.orderWebhook.remove }),
    );
    const removeDialog = screen.getByRole("alertdialog");
    expect(removeDialog).toHaveTextContent(
      crmEn.orderWebhook.removeDescription,
    );
    fireEvent.click(
      within(removeDialog).getByRole("button", {
        name: crmEn.orderWebhook.removeConfirm,
      }),
    );
    await waitFor(() =>
      expect(mockBackendVoid).toHaveBeenCalledWith(
        BACKEND_PATHS.orderWebhook,
        expect.objectContaining({ method: "DELETE" }),
      ),
    );
    expect(
      await screen.findByRole("button", { name: crmEn.orderWebhook.generate }),
    ).toBeInTheDocument();
  });
});
