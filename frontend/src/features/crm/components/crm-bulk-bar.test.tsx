import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";

import { ERROR_CODES } from "@/constants/error-codes";
import { PERMISSIONS } from "@/constants/permissions";
import { ApiError } from "@/lib/errors";
import { CrmBulkBar } from "./crm-bulk-bar";

beforeAll(() => {
  window.HTMLElement.prototype.scrollIntoView = vi.fn();
  window.HTMLElement.prototype.hasPointerCapture = vi.fn();
  window.HTMLElement.prototype.releasePointerCapture = vi.fn();
});

vi.mock("next-intl", () => ({
  useLocale: () => "en",
  useTranslations: () => (key: string) => key,
}));

let activePermissions: string[] = [];
vi.mock("@/features/session/components/can", () => ({
  useCan: (perm: string) => activePermissions.includes(perm),
  Can: ({
    permission,
    children,
  }: {
    permission: string;
    children: React.ReactNode;
  }) => (activePermissions.includes(permission) ? children : null),
}));

vi.mock("@/features/crm/hooks/use-owners", () => ({
  useOwners: () => ({
    isFetching: false,
    data: {
      items: [
        {
          id: "u-1",
          displayName: "Alice",
          email: "alice@test.local",
          isActive: true,
        },
      ],
    },
  }),
}));

vi.mock("@/features/crm/hooks/use-tags", () => ({
  useTags: () => ({
    isPending: false,
    error: null,
    refetch: vi.fn(),
    data: {
      items: [
        { id: "t-1", name: "VIP", colorIndex: 0 },
        { id: "t-2", name: "Lead", colorIndex: 1 },
      ],
    },
  }),
}));

vi.mock("@/features/campaigns/hooks/use-library", () => ({
  useSegments: () => ({
    isPending: false,
    error: null,
    refetch: vi.fn(),
    data: {
      items: [{ id: "s-1", name: "Customers in Poland" }],
    },
  }),
}));

const toastMocks = vi.hoisted(() => ({
  success: vi.fn(),
  info: vi.fn(),
}));

vi.mock("@/lib/toasts", () => ({
  showSuccessToast: (...args: unknown[]) => toastMocks.success(...args),
  showInfoToast: (...args: unknown[]) => toastMocks.info(...args),
  showErrorToast: vi.fn(),
  showWarningToast: vi.fn(),
  useUndoToast: () => vi.fn(),
}));

afterEach(() => {
  cleanup();
  toastMocks.success.mockReset();
  toastMocks.info.mockReset();
});

describe("CrmBulkBar permissions and actions", () => {
  it("hides delete button when user lacks delete permission (sales_rep role)", () => {
    activePermissions = [PERMISSIONS.contactsWrite];

    render(
      <CrmBulkBar
        selectedCount={3}
        writePermission={PERMISSIONS.contactsWrite}
        deletePermission={PERMISSIONS.contactsDelete}
        onAssignOwner={vi.fn()}
        onDelete={vi.fn()}
        clearSelection={vi.fn()}
      />,
    );

    expect(screen.getByText("assignOwner")).toBeInTheDocument();
    expect(screen.queryByText("delete")).toBeNull();
  });

  it("shows delete button when user has delete permission (manager or admin)", async () => {
    activePermissions = [PERMISSIONS.contactsWrite, PERMISSIONS.contactsDelete];

    const onDelete = vi.fn();
    render(
      <CrmBulkBar
        selectedCount={2}
        writePermission={PERMISSIONS.contactsWrite}
        deletePermission={PERMISSIONS.contactsDelete}
        onAssignOwner={vi.fn()}
        onDelete={onDelete}
        clearSelection={vi.fn()}
      />,
    );

    expect(screen.getByText("assignOwner")).toBeInTheDocument();
    const deleteBtn = screen.getByText("delete");
    expect(deleteBtn).toBeInTheDocument();
  });

  it("opens assign owner dialog and triggers onAssignOwner", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];
    const onAssign = vi.fn().mockResolvedValue(undefined);
    const clearSelection = vi.fn();

    render(
      <CrmBulkBar
        selectedCount={2}
        writePermission={PERMISSIONS.contactsWrite}
        deletePermission={PERMISSIONS.contactsDelete}
        onAssignOwner={onAssign}
        onDelete={vi.fn()}
        clearSelection={clearSelection}
      />,
    );

    fireEvent.click(screen.getByText("assignOwner"));
    expect(
      screen.getByRole("heading", { name: "assignOwnerDialogTitle" }),
    ).toBeInTheDocument();

    const trigger = screen.getByRole("button", { name: "selectOwner" });
    fireEvent.click(trigger);

    const option = await screen.findByText(/Alice/);
    fireEvent.click(option);

    fireEvent.click(screen.getByRole("button", { name: "assign" }));

    await waitFor(() => {
      expect(onAssign).toHaveBeenCalledWith("u-1");
      expect(clearSelection).toHaveBeenCalled();
    });
  });

  it("shows error and keeps selection when onAssignOwner fails", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];
    const error = new ApiError({
      kind: "not_found",
      status: 404,
      code: ERROR_CODES.contactNotFound,
      detail: "Row not found",
      traceId: null,
      fieldErrors: {},
    });
    const onAssign = vi.fn().mockRejectedValue(error);
    const clearSelection = vi.fn();

    render(
      <CrmBulkBar
        selectedCount={2}
        writePermission={PERMISSIONS.contactsWrite}
        deletePermission={PERMISSIONS.contactsDelete}
        onAssignOwner={onAssign}
        onDelete={vi.fn()}
        clearSelection={clearSelection}
      />,
    );

    fireEvent.click(screen.getByText("assignOwner"));

    const trigger = screen.getByRole("button", { name: "selectOwner" });
    fireEvent.click(trigger);
    const option = await screen.findByText(/Alice/);
    fireEvent.click(option);

    fireEvent.click(screen.getByRole("button", { name: "assign" }));

    await waitFor(() => {
      expect(screen.getByRole("alert")).toBeInTheDocument();
      expect(screen.getByText("Row not found")).toBeInTheDocument();
    });

    expect(clearSelection).not.toHaveBeenCalled();
    expect(screen.getByRole("button", { name: "assign" })).not.toBeDisabled();
  });

  it("closes dialog on Escape key", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];

    render(
      <CrmBulkBar
        selectedCount={2}
        writePermission={PERMISSIONS.contactsWrite}
        deletePermission={PERMISSIONS.contactsDelete}
        onAssignOwner={vi.fn()}
        onDelete={vi.fn()}
        clearSelection={vi.fn()}
      />,
    );

    fireEvent.click(screen.getByText("assignOwner"));
    expect(
      screen.getByRole("heading", { name: "assignOwnerDialogTitle" }),
    ).toBeInTheDocument();

    fireEvent.keyDown(document.body, {
      key: "Escape",
      code: "Escape",
    });

    await waitFor(() => {
      expect(
        screen.queryByRole("heading", { name: "assignOwnerDialogTitle" }),
      ).toBeNull();
    });
  });
});

function apiError(detail: string) {
  return new ApiError({
    kind: "not_found",
    status: 404,
    code: ERROR_CODES.contactNotFound,
    detail,
    traceId: null,
    fieldErrors: {},
  });
}

describe("CrmBulkBar contact bulk actions", () => {
  const baseProps = {
    selectedCount: 2,
    writePermission: PERMISSIONS.contactsWrite,
    deletePermission: PERMISSIONS.contactsDelete,
    onAssignOwner: vi.fn(),
    onDelete: vi.fn(),
  };

  it("gates tag and segment buttons by permission and only shows them when supported", () => {
    activePermissions = [];
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={vi.fn()}
        onTagContacts={vi.fn()}
        onAddToSegment={vi.fn()}
      />,
    );
    expect(screen.queryByText("tags")).toBeNull();
    expect(screen.queryByText("addToSegment")).toBeNull();
    cleanup();

    activePermissions = [PERMISSIONS.contactsWrite];
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={vi.fn()}
        onTagContacts={vi.fn()}
        onAddToSegment={vi.fn()}
      />,
    );
    expect(screen.getByText("tags")).toBeInTheDocument();
    expect(screen.queryByText("addToSegment")).toBeNull();
    cleanup();

    activePermissions = [PERMISSIONS.campaignsManage];
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={vi.fn()}
        onTagContacts={vi.fn()}
        onAddToSegment={vi.fn()}
      />,
    );
    expect(screen.getByText("addToSegment")).toBeInTheDocument();
    expect(screen.queryByText("tags")).toBeNull();
    cleanup();

    activePermissions = [
      PERMISSIONS.contactsWrite,
      PERMISSIONS.campaignsManage,
    ];
    render(<CrmBulkBar {...baseProps} clearSelection={vi.fn()} />);
    expect(screen.queryByText("tags")).toBeNull();
    expect(screen.queryByText("addToSegment")).toBeNull();
  });

  it("adds tags through the modal and clears selection on success", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];
    const onTagContacts = vi.fn().mockResolvedValue(undefined);
    const clearSelection = vi.fn();
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={clearSelection}
        onTagContacts={onTagContacts}
      />,
    );

    fireEvent.click(screen.getByText("tags"));
    expect(
      screen.getByRole("heading", { name: "tagDialogTitle" }),
    ).toBeInTheDocument();
    const submit = screen.getByRole("button", { name: "tagAddSubmit" });
    expect(submit).toBeDisabled();

    fireEvent.click(screen.getByRole("button", { name: "VIP" }));
    fireEvent.click(screen.getByRole("button", { name: "Lead" }));
    expect(submit).not.toBeDisabled();

    fireEvent.click(submit);
    await waitFor(() => {
      expect(onTagContacts).toHaveBeenCalledWith("add", ["t-1", "t-2"]);
      expect(clearSelection).toHaveBeenCalled();
    });
    expect(toastMocks.success).toHaveBeenCalledWith("tagsAdded");
    expect(
      screen.queryByRole("heading", { name: "tagDialogTitle" }),
    ).toBeNull();
  });

  it("removes tags in remove mode", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];
    const onTagContacts = vi.fn().mockResolvedValue(undefined);
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={vi.fn()}
        onTagContacts={onTagContacts}
      />,
    );

    fireEvent.click(screen.getByText("tags"));
    fireEvent.click(screen.getByRole("button", { name: "tagModeRemove" }));
    fireEvent.click(screen.getByRole("button", { name: "VIP" }));
    fireEvent.click(screen.getByRole("button", { name: "tagRemoveSubmit" }));

    await waitFor(() => {
      expect(onTagContacts).toHaveBeenCalledWith("remove", ["t-1"]);
    });
  });

  it("shows a localized error and keeps selection and chosen tags when tagging fails", async () => {
    activePermissions = [PERMISSIONS.contactsWrite];
    const onTagContacts = vi.fn().mockRejectedValue(apiError("Row not found"));
    const clearSelection = vi.fn();
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={clearSelection}
        onTagContacts={onTagContacts}
      />,
    );

    fireEvent.click(screen.getByText("tags"));
    fireEvent.click(screen.getByRole("button", { name: "VIP" }));
    fireEvent.click(screen.getByRole("button", { name: "tagAddSubmit" }));

    await waitFor(() => {
      expect(screen.getByText("Row not found")).toBeInTheDocument();
    });
    expect(clearSelection).not.toHaveBeenCalled();
    expect(screen.getByRole("button", { name: "VIP" })).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    expect(
      screen.getByRole("button", { name: "tagAddSubmit" }),
    ).not.toBeDisabled();
    expect(toastMocks.success).not.toHaveBeenCalled();
  });

  it("adds contacts to a segment with an idempotency key and shows a success toast", async () => {
    activePermissions = [PERMISSIONS.campaignsManage];
    const onAddToSegment = vi.fn().mockResolvedValue(2);
    const clearSelection = vi.fn();
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={clearSelection}
        onAddToSegment={onAddToSegment}
      />,
    );

    fireEvent.click(screen.getByText("addToSegment"));
    expect(
      screen.getByRole("heading", { name: "addToSegmentDialogTitle" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "segmentAddSubmit" }),
    ).toBeDisabled();

    fireEvent.click(
      screen.getByRole("option", { name: "Customers in Poland" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "segmentAddSubmit" }));

    await waitFor(() => {
      expect(onAddToSegment).toHaveBeenCalledWith(
        "s-1",
        "Customers in Poland",
        expect.any(String),
      );
      expect(clearSelection).toHaveBeenCalled();
    });
    expect(toastMocks.success).toHaveBeenCalledWith("addedToSegment");
  });

  it("notes when all selected contacts are already in the segment", async () => {
    activePermissions = [PERMISSIONS.campaignsManage];
    const onAddToSegment = vi.fn().mockResolvedValue(0);
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={vi.fn()}
        onAddToSegment={onAddToSegment}
      />,
    );

    fireEvent.click(screen.getByText("addToSegment"));
    fireEvent.click(
      screen.getByRole("option", { name: "Customers in Poland" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "segmentAddSubmit" }));

    await waitFor(() => {
      expect(toastMocks.info).toHaveBeenCalledWith("segmentAllAlreadyMembers");
    });
  });

  it("keeps the selected segment and contact selection when adding to a segment fails", async () => {
    activePermissions = [PERMISSIONS.campaignsManage];
    const onAddToSegment = vi
      .fn()
      .mockRejectedValue(apiError("Segment missing"));
    const clearSelection = vi.fn();
    render(
      <CrmBulkBar
        {...baseProps}
        clearSelection={clearSelection}
        onAddToSegment={onAddToSegment}
      />,
    );

    fireEvent.click(screen.getByText("addToSegment"));
    fireEvent.click(
      screen.getByRole("option", { name: "Customers in Poland" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "segmentAddSubmit" }));

    await waitFor(() => {
      expect(screen.getByText("Segment missing")).toBeInTheDocument();
    });
    expect(clearSelection).not.toHaveBeenCalled();
    expect(
      screen.getByRole("option", { name: "Customers in Poland" }),
    ).toHaveAttribute("aria-selected", "true");
    expect(toastMocks.success).not.toHaveBeenCalled();
  });
});
