import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import commonEn from "../../../../messages/en/common.json";
import crmEn from "../../../../messages/en/crm.json";
import errorsEn from "../../../../messages/en/errors.json";
import formsEn from "../../../../messages/en/forms.json";
import tableEn from "../../../../messages/en/table.json";
import validationEn from "../../../../messages/en/validation.json";

const mockBackendJson = vi.fn();

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mockBackendJson(...args),
}));

vi.mock("@/lib/toasts", () => ({
  showErrorToast: vi.fn(),
  showSuccessToast: vi.fn(),
}));

vi.mock("@/features/crm/hooks/use-custom-fields", () => ({
  useCustomFields: () => ({ data: [] }),
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({
    href,
    children,
    ...props
  }: {
    href: string;
    children: ReactNode;
    [key: string]: unknown;
  }) => (
    <a href={href} {...props}>
      {children}
    </a>
  ),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const { CsvImportWizard } = await import("./csv-import-wizard");

const PREVIEW = {
  kind: "contacts",
  totalRows: 4,
  validRows: 3,
  createRows: 2,
  updateRows: 1,
  duplicateRows: 0,
  invalidRows: 1,
  hasMoreErrors: true,
  sampleRows: [
    {
      rowNumber: 2,
      action: "create",
      identifier: "Ada",
      summary: "Row can be created.",
      values: { first_name: "Ada" },
    },
    {
      rowNumber: 3,
      action: "error",
      identifier: "bad-email",
      summary: "Row has errors.",
      values: { first_name: "Bad" },
    },
  ],
  errors: [
    {
      rowNumber: 3,
      field: "email",
      errorCode: "crm.import.email_invalid",
      message: "The email address is not valid.",
      rawIdentifier: "bad-email",
    },
  ],
};

const COMPLETED_JOB = {
  id: "imp-1",
  kind: "contacts",
  status: "completed",
  duplicateMode: "skip",
  totalRows: 4,
  processedRows: 4,
  createdRows: 2,
  updatedRows: 1,
  skippedRows: 0,
  failedRows: 1,
  hasErrorReport: true,
  errorCode: null,
  createdAt: "2026-12-14T10:00:00Z",
  completedAt: "2026-12-14T10:00:02Z",
  expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
};

function newClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

function renderWizard(kind: "contacts" | "orders") {
  return render(
    <QueryClientProvider client={newClient()}>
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
        <CsvImportWizard kind={kind} />
      </NextIntlClientProvider>
    </QueryClientProvider>,
  );
}

async function uploadCsv(name: string, content: string) {
  const input = screen.getByLabelText("CSV file");
  const file = new File([content], name, { type: "text/csv" });
  fireEvent.change(input, { target: { files: [file] } });
  await screen.findByText(name);
}

beforeEach(() => {
  mockBackendJson.mockReset();
  mockBackendJson.mockImplementation((path: string) => {
    if (path === "/contacts/imports/preview") {
      return Promise.resolve(PREVIEW);
    }
    if (path === "/contacts/imports") {
      return Promise.resolve(COMPLETED_JOB);
    }
    return Promise.reject(new Error(`Unexpected path ${path}`));
  });
});

afterEach(cleanup);

describe("CsvImportWizard", () => {
  it("walks from upload through mapped preview to the run report with an error report link", async () => {
    renderWizard("contacts");

    expect(
      screen.getByRole("heading", { name: "Import contacts CSV" }),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeDisabled();

    await uploadCsv(
      "contacts.csv",
      "first_name,email\nAda,ada@example.com\nBad,bad-email\nGrace,grace@example.com\n",
    );

    expect(screen.getByText("Estimated rows")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    expect(await screen.findByLabelText("First name")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeEnabled();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    expect(
      await screen.findByText("The email address is not valid."),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        "Showing the first 1 errors. Download the full error report after the import.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeEnabled();

    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    const downloadLink = await screen.findByRole("link", {
      name: "Download error report",
    });
    expect(downloadLink).toHaveAttribute(
      "href",
      "/api/backend/contacts/imports/imp-1/errors",
    );
    expect(downloadLink).toHaveAttribute("download");
    expect(
      screen.getByRole("link", { name: "Go to contacts" }),
    ).toHaveAttribute("href", "/app/contacts");
    expect(screen.getByText("Import completed")).toBeInTheDocument();

    expect(mockBackendJson).toHaveBeenCalledWith(
      "/contacts/imports/preview",
      expect.objectContaining({
        method: "POST",
        body: expect.objectContaining({
          delimiter: ",",
          columnMapping: expect.objectContaining({
            first_name: "first_name",
            email: "email",
          }),
          duplicateMode: "skip",
        }),
      }),
    );
    expect(mockBackendJson).toHaveBeenCalledWith(
      "/contacts/imports",
      expect.objectContaining({
        method: "POST",
        headers: { "Idempotency-Key": expect.any(String) },
      }),
    );
  });

  it("requires at least one contact identifier mapping for orders", async () => {
    renderWizard("orders");

    expect(
      screen.getByText(
        "Import contacts first so orders can match them by external reference or email.",
      ),
    ).toBeInTheDocument();

    await uploadCsv(
      "orders.csv",
      "order_id,order_date,amount,notes\nINV-1,2026-01-01,42.50,gift\n",
    );
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    expect(
      await screen.findByText(
        "Map at least one of Contact external reference or Contact email so each order can match a contact.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeDisabled();

    fireEvent.click(screen.getByRole("button", { name: /Upload/i }));
    await uploadCsv(
      "orders-with-contact.csv",
      "order_id,order_date,amount,customer_email\nINV-1,2026-01-01,42.50,ada@example.com\n",
    );
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    await waitFor(() => {
      expect(screen.getByRole("button", { name: "Next" })).toBeEnabled();
    });
  });

  it("locks step navigation while an import is running", async () => {
    const runningJob = {
      ...COMPLETED_JOB,
      status: "running",
      processedRows: 0,
      createdRows: 0,
      updatedRows: 0,
      skippedRows: 0,
      failedRows: 0,
      hasErrorReport: false,
      completedAt: null,
      expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    };
    mockBackendJson.mockImplementation((path: string) => {
      if (path === "/contacts/imports/preview") return Promise.resolve(PREVIEW);
      if (path === "/contacts/imports") return Promise.resolve(runningJob);
      return new Promise(() => {});
    });
    renderWizard("contacts");

    await uploadCsv(
      "contacts.csv",
      "first_name,email\nAda,ada@example.com\nBad,bad-email\nGrace,grace@example.com\n",
    );
    fireEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(await screen.findByLabelText("First name")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(
      await screen.findByText("The email address is not valid."),
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    expect(await screen.findByText("Importing rows...")).toBeInTheDocument();
    const uploadButton = screen.getByRole("button", { name: "Upload" });
    const mappingButton = screen.getByRole("button", {
      name: "Column mapping",
    });
    expect(uploadButton).toBeDisabled();
    expect(mappingButton).toBeDisabled();

    fireEvent.click(mappingButton);

    expect(screen.queryByLabelText("First name")).not.toBeInTheDocument();
    expect(screen.getByText("Importing rows...")).toBeInTheDocument();
  });

  it("does not render stale preview errors on the report when the job has no failed rows", async () => {
    mockBackendJson.mockImplementation((path: string) => {
      if (path === "/contacts/imports/preview") return Promise.resolve(PREVIEW);
      if (path === "/contacts/imports") {
        return Promise.resolve({
          ...COMPLETED_JOB,
          failedRows: 0,
          hasErrorReport: false,
          expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        });
      }
      return Promise.reject(new Error(`Unexpected path ${path}`));
    });
    renderWizard("contacts");

    await uploadCsv(
      "contacts.csv",
      "first_name,email\nAda,ada@example.com\nBad,bad-email\nGrace,grace@example.com\n",
    );
    fireEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(await screen.findByLabelText("First name")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));
    expect(
      await screen.findByText("The email address is not valid."),
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Next" }));

    expect(await screen.findByText("Import completed")).toBeInTheDocument();
    expect(
      screen.getByText("No errors found. Every row was processed."),
    ).toBeInTheDocument();
    expect(
      screen.queryByText("The email address is not valid."),
    ).not.toBeInTheDocument();
  });
});
