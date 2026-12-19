import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import {
  act,
  cleanup,
  fireEvent,
  render,
  renderHook,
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
import { ERROR_CODES } from "@/constants/error-codes";
import type { SavedTableView } from "@/features/crm/saved-views/saved-view-state";
import { ApiError } from "@/lib/errors";
import { SavedViewsMenu } from "./saved-views-menu";

const mocks = vi.hoisted(() => ({
  views: [] as SavedTableView[],
  create: vi.fn(),
  update: vi.fn(),
  remove: vi.fn(),
  backendJson: vi.fn(),
  backendVoid: vi.fn(),
  canOrgManage: false,
  toast: vi.fn(),
}));

vi.mock("@/features/crm/hooks/use-saved-views", () => ({
  useSavedViews: () => ({
    data: mocks.views,
    isPending: false,
    isFetching: false,
    error: null,
    refetch: vi.fn(),
  }),
  useSavedViewMutations: () => ({
    create: mocks.create,
    update: mocks.update,
    remove: mocks.remove,
  }),
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: (permission: string) =>
    permission === "org.manage" && mocks.canOrgManage,
}));

vi.mock("@/lib/toasts", () => ({
  showSuccessToast: (...args: unknown[]) => mocks.toast(...args),
  showErrorToast: vi.fn(),
  showInfoToast: vi.fn(),
  showWarningToast: vi.fn(),
  useUndoToast: () => vi.fn(),
}));

vi.mock("@/lib/api/bff-client", () => ({
  backendJson: (...args: unknown[]) => mocks.backendJson(...args),
  backendVoid: (...args: unknown[]) => mocks.backendVoid(...args),
}));

const privateView: SavedTableView = {
  id: "view-1",
  tableKey: "contacts",
  name: "My VIPs",
  isShared: false,
  isOwner: true,
  state: {
    filters: { q: "vip" },
    sort: "name",
    order: "asc",
    pageSize: 50,
    density: "comfortable",
    hiddenColumns: ["phone"],
  },
  version: 3,
};

const sharedView: SavedTableView = {
  id: "view-2",
  tableKey: "contacts",
  name: "Team pipeline",
  isShared: true,
  isOwner: false,
  state: { filters: { tagId: "tag-1" } },
  version: 7,
};

const ownedSharedView: SavedTableView = {
  ...sharedView,
  id: "view-5",
  name: "Owned team view",
  isOwner: true,
};

const currentState = {
  filters: { q: "acme" },
  sort: "name",
  order: "desc",
  pageSize: 20,
  density: "compact",
  hiddenColumns: [],
};

const labels = crmEn.savedViews;

const intlMessages = {
  common: commonEn,
  crm: crmEn,
  errors: errorsEn,
  forms: formsEn,
};

function renderMenu(
  overrides: {
    isModified?: boolean;
    onApply?: (state: SavedTableView["state"]) => void;
    onReset?: () => void;
  } = {},
) {
  const onApply = overrides.onApply ?? vi.fn();
  const onReset = overrides.onReset ?? vi.fn();
  render(
    <NextIntlClientProvider locale="en" messages={intlMessages}>
      <SavedViewsMenu
        tableKey="contacts"
        currentState={currentState}
        isModified={overrides.isModified ?? false}
        onApply={onApply}
        onReset={onReset}
      />
    </NextIntlClientProvider>,
  );
  return { onApply, onReset };
}

function openMenu() {
  fireEvent.click(screen.getByTitle(labels.title));
}

beforeEach(() => {
  mocks.views = [privateView, sharedView];
  mocks.create.mockReset();
  mocks.update.mockReset();
  mocks.remove.mockReset();
  mocks.backendJson.mockReset();
  mocks.backendVoid.mockReset();
  mocks.canOrgManage = false;
  mocks.toast.mockReset();
});

afterEach(cleanup);

function createHookWrapper(queryClient: QueryClient) {
  return function HookWrapper({ children }: { children: ReactNode }) {
    return (
      <QueryClientProvider client={queryClient}>
        <NextIntlClientProvider locale="en" messages={intlMessages}>
          {children}
        </NextIntlClientProvider>
      </QueryClientProvider>
    );
  };
}

function savedViewsListRequests() {
  return mocks.backendJson.mock.calls.filter(
    (call) => !(call[1] as { method?: string } | undefined)?.method,
  ).length;
}

describe("SavedViewsMenu", () => {
  it("lists private and shared views, marking shared ones and gating actions", () => {
    renderMenu();
    openMenu();

    expect(screen.getByText("My VIPs")).toBeInTheDocument();
    expect(screen.getByText("Team pipeline")).toBeInTheDocument();
    expect(screen.getByText(labels.shared)).toBeInTheDocument();

    expect(
      screen.getByRole("button", {
        name: labels.updateAria.replace("{name}", "My VIPs"),
      }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: labels.deleteAria.replace("{name}", "Team pipeline"),
      }),
    ).toBeNull();
  });

  it("applies a saved view and shows its name on the trigger", () => {
    const { onApply } = renderMenu();
    openMenu();

    fireEvent.click(screen.getByRole("button", { name: /Team pipeline/ }));

    expect(onApply).toHaveBeenCalledWith(sharedView.state);
    expect(
      screen.getByRole("button", { name: "Team pipeline" }),
    ).toBeInTheDocument();
  });

  it("saves the current view and hides organization sharing without org.manage", async () => {
    mocks.create.mockResolvedValue({
      ...privateView,
      id: "view-3",
      name: "New view",
    });
    renderMenu();
    openMenu();
    fireEvent.click(screen.getByRole("button", { name: labels.saveCurrent }));

    expect(
      screen.getByRole("heading", { name: labels.dialog.saveTitle }),
    ).toBeInTheDocument();
    const submit = screen.getByRole("button", { name: labels.dialog.save });
    expect(submit).toBeDisabled();
    expect(screen.queryByRole("checkbox")).toBeNull();

    fireEvent.change(screen.getByLabelText(/View name/), {
      target: { value: "New view" },
    });
    expect(submit).not.toBeDisabled();
    fireEvent.click(submit);

    await waitFor(() => {
      expect(mocks.create).toHaveBeenCalledWith({
        tableKey: "contacts",
        name: "New view",
        isShared: false,
        state: currentState,
      });
    });
  });

  it("offers organization sharing to org.manage users when saving a view", async () => {
    mocks.canOrgManage = true;
    mocks.create.mockResolvedValue({
      ...privateView,
      id: "view-4",
      name: "Shared view",
      isShared: true,
    });
    renderMenu();
    openMenu();
    fireEvent.click(screen.getByRole("button", { name: labels.saveCurrent }));

    fireEvent.change(screen.getByLabelText(/View name/), {
      target: { value: "Shared view" },
    });
    fireEvent.click(screen.getByRole("checkbox"));
    fireEvent.click(screen.getByRole("button", { name: labels.dialog.save }));

    await waitFor(() => {
      expect(mocks.create).toHaveBeenCalledWith({
        tableKey: "contacts",
        name: "Shared view",
        isShared: true,
        state: currentState,
      });
    });
  });

  it("updates a view with current settings and renames it from the dialog", async () => {
    mocks.update.mockResolvedValue(privateView);
    renderMenu();

    openMenu();
    fireEvent.click(
      screen.getByRole("button", {
        name: labels.updateAria.replace("{name}", "My VIPs"),
      }),
    );
    await waitFor(() => {
      expect(mocks.update).toHaveBeenCalledWith("view-1", {
        name: "My VIPs",
        isShared: false,
        state: currentState,
        version: 3,
      });
    });

    mocks.update.mockClear();
    fireEvent.click(
      screen.getByRole("button", {
        name: labels.renameAria.replace("{name}", "My VIPs"),
      }),
    );
    expect(
      screen.getByRole("heading", { name: labels.dialog.renameTitle }),
    ).toBeInTheDocument();
    const input = screen.getByLabelText(/View name/);
    expect(input).toHaveValue("My VIPs");
    const submit = screen.getByRole("button", {
      name: labels.dialog.renameSubmit,
    });
    expect(submit).toBeDisabled();

    fireEvent.change(input, { target: { value: "Renamed VIPs" } });
    fireEvent.click(submit);

    await waitFor(() => {
      expect(mocks.update).toHaveBeenCalledWith("view-1", {
        name: "Renamed VIPs",
        isShared: false,
        state: privateView.state,
        version: 3,
      });
    });
  });

  it("deletes a view only after the non-dismissible destructive confirmation", async () => {
    mocks.remove.mockResolvedValue(undefined);
    renderMenu();
    openMenu();

    fireEvent.click(
      screen.getByRole("button", {
        name: labels.deleteAria.replace("{name}", "My VIPs"),
      }),
    );
    const dialog = screen.getByRole("alertdialog");
    expect(dialog).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { name: labels.deleteConfirm.title }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        labels.deleteConfirm.description.replace("{name}", "My VIPs"),
      ),
    ).toBeInTheDocument();

    fireEvent.keyDown(document.body, { key: "Escape", code: "Escape" });
    expect(screen.getByRole("alertdialog")).toBeInTheDocument();
    expect(mocks.remove).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole("button", { name: labels.delete }));

    await waitFor(() => {
      expect(mocks.remove).toHaveBeenCalledWith("view-1");
    });
    await waitFor(() => {
      expect(screen.queryByRole("alertdialog")).toBeNull();
    });
  });

  it("shows Reset view when the table is modified and resets it", () => {
    const { onReset } = renderMenu({ isModified: true });
    openMenu();

    fireEvent.click(screen.getByRole("button", { name: labels.reset }));
    expect(onReset).toHaveBeenCalled();
  });

  it("hides edit actions on a shared view owned by a user without org.manage", () => {
    mocks.views = [ownedSharedView];
    renderMenu();
    openMenu();

    expect(screen.getByText("Owned team view")).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: labels.updateAria.replace("{name}", "Owned team view"),
      }),
    ).toBeNull();
    expect(
      screen.queryByRole("button", {
        name: labels.renameAria.replace("{name}", "Owned team view"),
      }),
    ).toBeNull();
    expect(
      screen.queryByRole("button", {
        name: labels.deleteAria.replace("{name}", "Owned team view"),
      }),
    ).toBeNull();
  });

  it("refetches saved views when an update hits a version conflict", async () => {
    mocks.backendJson.mockImplementation(
      (_path: string, options?: { method?: string }) => {
        if (options?.method === "PUT") {
          return Promise.reject(
            new ApiError({
              kind: "conflict",
              status: 409,
              code: ERROR_CODES.savedViewVersionConflict,
              detail: "Saved view changed",
              traceId: null,
              fieldErrors: {},
            }),
          );
        }
        return Promise.resolve([privateView]);
      },
    );
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    const actualHooks = await vi.importActual<
      typeof import("@/features/crm/hooks/use-saved-views")
    >("@/features/crm/hooks/use-saved-views");
    const { result } = renderHook(
      () => ({
        views: actualHooks.useSavedViews("contacts"),
        mutations: actualHooks.useSavedViewMutations("contacts"),
      }),
      { wrapper: createHookWrapper(queryClient) },
    );

    await waitFor(() => {
      expect(result.current.views.data).toEqual([privateView]);
    });
    expect(savedViewsListRequests()).toBe(1);

    await act(async () => {
      await expect(
        result.current.mutations.update("view-1", {
          name: privateView.name,
          isShared: privateView.isShared,
          state: privateView.state,
          version: privateView.version,
        }),
      ).rejects.toThrow("Saved view changed");
    });

    await waitFor(() => {
      expect(savedViewsListRequests()).toBeGreaterThan(1);
    });
  });

  it("refetches saved views when deleting a missing view returns not_found", async () => {
    mocks.backendJson.mockResolvedValue([privateView]);
    mocks.backendVoid.mockRejectedValue(
      new ApiError({
        kind: "not_found",
        status: 404,
        code: ERROR_CODES.savedViewNotFound,
        detail: "Saved view not found",
        traceId: null,
        fieldErrors: {},
      }),
    );
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    const actualHooks = await vi.importActual<
      typeof import("@/features/crm/hooks/use-saved-views")
    >("@/features/crm/hooks/use-saved-views");
    const { result } = renderHook(
      () => ({
        views: actualHooks.useSavedViews("contacts"),
        mutations: actualHooks.useSavedViewMutations("contacts"),
      }),
      { wrapper: createHookWrapper(queryClient) },
    );

    await waitFor(() => {
      expect(result.current.views.data).toEqual([privateView]);
    });
    expect(savedViewsListRequests()).toBe(1);

    await act(async () => {
      await expect(result.current.mutations.remove("view-1")).rejects.toThrow(
        "Saved view not found",
      );
    });

    await waitFor(() => {
      expect(savedViewsListRequests()).toBeGreaterThan(1);
    });
  });
});
