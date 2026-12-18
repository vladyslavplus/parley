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

import campaignsEn from "../../../../messages/en/campaigns.json";
import commonEn from "../../../../messages/en/common.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import { BACKEND_PATHS } from "@/constants/routes";
import type {
  DeliveryWebhookConfig,
  DeliveryWebhookSecret,
} from "@/features/campaigns/types";
import { ApiError } from "@/lib/errors";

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

const { DeliveryWebhookCard } = await import("./delivery-webhook-card");

const UNCONFIGURED: DeliveryWebhookConfig = {
  configured: false,
  enabled: false,
  organizationId: "00000000-0000-0000-0000-000000000001",
  endpointPath: "webhooks/email-events/00000000-0000-0000-0000-000000000001",
  secretPrefix: null,
  secretRotatedAt: null,
  lastReceivedAt: null,
  timestampHeader: "X-Parley-Timestamp",
  signatureHeader: "X-Parley-Signature",
  replayWindowSeconds: 300,
};

let current: DeliveryWebhookConfig = UNCONFIGURED;
let rotations = 0;
let getError: unknown = null;
let writeText: ReturnType<typeof vi.fn>;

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
          campaigns: campaignsEn,
          common: commonEn,
          errors: errorsEn,
          forms: formsEn,
        }}
      >
        <DeliveryWebhookCard />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

beforeEach(() => {
  current = UNCONFIGURED;
  rotations = 0;
  getError = null;
  writeText = vi.fn().mockResolvedValue(undefined);
  Object.defineProperty(navigator, "clipboard", {
    configurable: true,
    value: { writeText },
  });
  mockBackendJson.mockReset();
  mockBackendVoid.mockReset();
  mockBackendJson.mockImplementation(
    (
      path: string,
      request: { method?: string; body?: { enabled?: boolean } },
    ) => {
      if (
        path === BACKEND_PATHS.deliveryWebhookRotate &&
        request.method === "POST"
      ) {
        rotations += 1;
        const secret = `whsec_secret_${rotations}`;
        const config: DeliveryWebhookConfig = {
          ...UNCONFIGURED,
          configured: true,
          enabled: true,
          secretPrefix: "whsec_test",
          secretRotatedAt: "2026-12-15T10:00:00Z",
        };
        current = config;
        const result: DeliveryWebhookSecret = { config, secret };
        return Promise.resolve(result);
      }
      if (path === BACKEND_PATHS.deliveryWebhook && request.method === "PUT") {
        current = { ...current, enabled: request.body?.enabled ?? false };
        return Promise.resolve(current);
      }
      if (
        path === BACKEND_PATHS.deliveryWebhook &&
        (request.method === undefined || request.method === "GET")
      ) {
        if (getError) return Promise.reject(getError);
        return Promise.resolve(current);
      }
      return Promise.resolve(current);
    },
  );
  mockBackendVoid.mockImplementation(
    (path: string, request: { method?: string }) => {
      if (
        path === BACKEND_PATHS.deliveryWebhook &&
        request.method === "DELETE"
      ) {
        current = UNCONFIGURED;
      }
      return Promise.resolve();
    },
  );
});

afterEach(cleanup);

describe("delivery webhook card", () => {
  it("generates a one-time secret, copies it and the endpoint, toggles the switch, rotates and removes the webhook", async () => {
    renderCard();

    fireEvent.click(
      await screen.findByRole("button", {
        name: campaignsEn.deliveryWebhook.generate,
      }),
    );

    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        BACKEND_PATHS.deliveryWebhookRotate,
        expect.objectContaining({ method: "POST", body: {} }),
      ),
    );
    const rotateRequest = mockBackendJson.mock.calls.find(
      ([path]) => path === BACKEND_PATHS.deliveryWebhookRotate,
    )?.[1] as { method?: string; headers?: unknown };
    expect(rotateRequest.method).toBe("POST");
    expect(rotateRequest.headers).toBeUndefined();
    expect(await screen.findByText("whsec_secret_1")).toBeInTheDocument();
    expect(
      screen.getByText(campaignsEn.deliveryWebhook.oneTimeTitle),
    ).toBeInTheDocument();
    expect(
      screen.getByText(`POST /${UNCONFIGURED.endpointPath}`),
    ).toBeInTheDocument();

    fireEvent.click(
      screen.getByRole("button", {
        name: campaignsEn.deliveryWebhook.copySecret,
      }),
    );
    await waitFor(() =>
      expect(writeText).toHaveBeenCalledWith("whsec_secret_1"),
    );
    fireEvent.click(
      screen.getByRole("button", {
        name: campaignsEn.deliveryWebhook.endpointCopy,
      }),
    );
    await waitFor(() =>
      expect(writeText).toHaveBeenCalledWith(`/${UNCONFIGURED.endpointPath}`),
    );

    fireEvent.click(
      screen.getByRole("button", { name: campaignsEn.deliveryWebhook.dismiss }),
    );
    await waitFor(() =>
      expect(screen.queryByText("whsec_secret_1")).not.toBeInTheDocument(),
    );
    expect(
      screen.queryByText(campaignsEn.deliveryWebhook.oneTimeTitle),
    ).not.toBeInTheDocument();

    const toggle = await screen.findByRole("switch", {
      name: campaignsEn.deliveryWebhook.enabledLabel,
    });
    expect(toggle).toHaveAttribute("aria-checked", "true");
    fireEvent.click(toggle);
    await waitFor(() =>
      expect(mockBackendJson).toHaveBeenCalledWith(
        BACKEND_PATHS.deliveryWebhook,
        expect.objectContaining({ method: "PUT", body: { enabled: false } }),
      ),
    );
    await waitFor(() =>
      expect(
        screen.getByRole("switch", {
          name: campaignsEn.deliveryWebhook.enabledLabel,
        }),
      ).toHaveAttribute("aria-checked", "false"),
    );

    fireEvent.click(
      screen.getByRole("button", { name: campaignsEn.deliveryWebhook.rotate }),
    );
    const rotateDialog = screen.getByRole("alertdialog");
    expect(rotateDialog).toHaveTextContent(
      campaignsEn.deliveryWebhook.rotateDescription,
    );
    fireEvent.click(
      within(rotateDialog).getByRole("button", {
        name: campaignsEn.deliveryWebhook.rotateConfirm,
      }),
    );
    expect(await screen.findByText("whsec_secret_2")).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument(),
    );

    fireEvent.click(
      screen.getByRole("button", { name: campaignsEn.deliveryWebhook.remove }),
    );
    const removeDialog = screen.getByRole("alertdialog");
    expect(removeDialog).toHaveTextContent(
      campaignsEn.deliveryWebhook.removeDescription,
    );
    fireEvent.click(
      within(removeDialog).getByRole("button", {
        name: campaignsEn.deliveryWebhook.removeConfirm,
      }),
    );
    await waitFor(() =>
      expect(mockBackendVoid).toHaveBeenCalledWith(
        BACKEND_PATHS.deliveryWebhook,
        expect.objectContaining({ method: "DELETE" }),
      ),
    );
    expect(
      await screen.findByRole("button", {
        name: campaignsEn.deliveryWebhook.generate,
      }),
    ).toBeInTheDocument();
  });

  it("shows the server error when the configuration fails to load", async () => {
    getError = new ApiError({
      kind: "server",
      status: 500,
      code: null,
      detail: "Delivery webhook settings are unavailable.",
      traceId: null,
      fieldErrors: {},
    });
    renderCard();

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Delivery webhook settings are unavailable.",
    );
  });
});
