import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { NuqsTestingAdapter } from "nuqs/adapters/testing";
import { afterEach, describe, expect, it, vi } from "vitest";

let mockIsError = false;
let mockIsFetching = false;
let canViewMl = true;
let lastFilters: Record<string, unknown> | null = null;
const mockRefetch = vi.fn();

vi.mock("next-intl", () => ({
  useLocale: () => "en",
  useTranslations: () => (key: string, params?: Record<string, unknown>) => {
    if (params?.owner) return `${key} ${params.owner}`;
    if (params?.tag) return `${key} ${params.tag}`;
    if (params?.count !== undefined) return `${key} ${params.count}`;
    return key;
  },
}));

vi.mock("@/i18n/navigation", () => ({
  Link: ({ children, href }: { children: React.ReactNode; href: string }) => (
    <a href={href}>{children}</a>
  ),
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock("@/features/session/components/can", () => ({
  Can: ({ children }: { children: React.ReactNode }) => children,
  useCan: () => canViewMl,
}));

const mockContacts = [
  {
    id: "c-1",
    firstName: "Sarah",
    lastName: "Connor",
    email: "sarah@sky.net",
    phone: "+1234567890",
    jobTitle: "Leader",
    companyId: null,
    ownerUserId: "u-1",
    tagIds: [],
    customFields: {},
    createdAt: "2026-01-01T10:00:00Z",
    updatedAt: "2026-01-01T10:00:00Z",
    version: 1,
    segment: "champions",
    clvSegment: "high_value_active",
    clvValue: "1241.5",
    clvCurrency: "GBP",
  },
];

vi.mock("@/features/crm/hooks/use-contacts", () => ({
  useContacts: (filters: Record<string, unknown>) => {
    lastFilters = filters;
    return {
      isPending: false,
      isFetching: mockIsFetching,
      isError: mockIsError,
      refetch: mockRefetch,
      data: mockIsError
        ? undefined
        : {
            items: mockContacts,
            nextCursor: "cursor-token-2",
          },
    };
  },
}));

vi.mock("@/features/crm/hooks/use-tags", () => ({
  useTags: () => ({ data: { items: [] } }),
}));

vi.mock("@/features/crm/hooks/use-custom-fields", () => ({
  useCustomFields: () => ({ data: [] }),
}));

vi.mock("@/lib/api/hooks/use-api", () => ({
  useMe: () => ({ data: { user: { id: "u-1" } } }),
}));

vi.mock("@/features/crm/hooks/use-companies", () => ({
  useCompanies: () => ({ data: { items: [] } }),
}));

vi.mock("@/features/crm/hooks/use-owners", () => ({
  useOwners: () => ({ data: { items: [] }, isFetching: false }),
}));

vi.mock("@/features/crm/hooks/use-crm-mutations", () => ({
  useCrmMutations: () => ({
    bulkAssignContactOwner: vi.fn(),
    bulkDeleteContacts: vi.fn(),
    restoreContact: vi.fn(),
    bulkAttachContactTags: vi.fn(),
    bulkDetachContactTags: vi.fn(),
  }),
}));

vi.mock("@/features/campaigns/hooks/use-segment-members", () => ({
  useSegmentMembers: () => ({
    addSegmentMembers: vi.fn(),
  }),
}));

vi.mock("@/features/crm/hooks/use-saved-views", () => ({
  useSavedViews: () => ({
    data: [],
    isPending: false,
    isFetching: false,
    error: null,
    refetch: vi.fn(),
  }),
  useSavedViewMutations: () => ({
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
  }),
}));

const { ContactsListView } = await import("./contacts-list-view");

afterEach(() => {
  cleanup();
  mockIsError = false;
  mockIsFetching = false;
  canViewMl = true;
  lastFilters = null;
});

describe("ContactsListView", () => {
  it("renders contact rows from query data", () => {
    render(
      <NuqsTestingAdapter>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    expect(screen.getByText("Sarah Connor")).toBeInTheDocument();
    expect(screen.getByText("sarah@sky.net")).toBeInTheDocument();
    expect(screen.getByText("Leader")).toBeInTheDocument();
  });

  it("opens preview drawer when clicking on a contact row", () => {
    render(
      <NuqsTestingAdapter>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    const row = screen.getByText("Sarah Connor").closest("tr");
    expect(row).not.toBeNull();
    fireEvent.click(row as HTMLElement);

    expect(screen.getByText("preview.openRecord")).toBeInTheDocument();
  });

  it("handles error state with preserved toolbar, retry action and conditional reset paging", () => {
    mockIsError = true;

    const { rerender } = render(
      <NuqsTestingAdapter searchParams="?after=bad-cursor">
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    // Header and toolbar are preserved
    expect(screen.getByText("title")).toBeInTheDocument();
    expect(
      screen.getByPlaceholderText("searchPlaceholder"),
    ).toBeInTheDocument();

    expect(screen.getByText("loadError")).toBeInTheDocument();
    const retryBtn = screen.getByRole("button", { name: /retry/i });
    expect(retryBtn).toBeInTheDocument();
    fireEvent.click(retryBtn);
    expect(mockRefetch).toHaveBeenCalled();

    // With after set, reset paging is offered
    const resetBtn = screen.getByRole("button", { name: /resetPaging/i });
    expect(resetBtn).toBeInTheDocument();
    fireEvent.click(resetBtn);

    // Without after set, reset paging button is hidden
    rerender(
      <NuqsTestingAdapter searchParams="">
        <ContactsListView />
      </NuqsTestingAdapter>,
    );
    expect(screen.queryByRole("button", { name: /resetPaging/i })).toBeNull();
  });

  it("keeps rows visible while next page is fetching and does not swap to skeletons", () => {
    mockIsFetching = true;

    render(
      <NuqsTestingAdapter>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    // Existing rows remain rendered
    expect(screen.getByText("Sarah Connor")).toBeInTheDocument();
    // Table is not in skeleton loading state
    expect(screen.queryByTestId("table-skeleton")).toBeNull();
  });

  it("opens the create dialog from the home empty-state deep link", async () => {
    const { NewOrganizationEmpty } =
      await import("@/features/insights/components/new-organization-empty");
    const { contactCreateParser, CONTACT_CREATE_PARAM } =
      await import("@/features/crm/hooks/use-contact-create-param");

    // The home empty state renders the link; its query must be the one the
    // contacts page reads as "dialog open", not a hand-written value.
    render(
      <NuqsTestingAdapter>
        <NewOrganizationEmpty />
      </NuqsTestingAdapter>,
    );
    const href = screen
      .getByRole("link", { name: "addContact" })
      .getAttribute("href");
    cleanup();

    const search = href?.slice(href.indexOf("?")) ?? "";
    // The value is the one the parser in the hook reads; `?new=1` would be false.
    const value = new URLSearchParams(search).get(CONTACT_CREATE_PARAM) ?? "";
    expect(contactCreateParser.parse(value)).toBe(true);

    render(
      <NuqsTestingAdapter searchParams={search}>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByLabelText(/firstName/)).toBeInTheDocument();
  });

  it("shows the CLV segment column to every reader and gates the CLV value column", () => {
    canViewMl = false;
    render(
      <NuqsTestingAdapter>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    expect(
      screen.getByRole("columnheader", { name: "columns.clvSegment" }),
    ).toBeInTheDocument();
    expect(
      screen.getByText("scoring.clvSegments.highValueActive"),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("columnheader", { name: "columns.clvValue" }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText("£1,241.50")).not.toBeInTheDocument();

    cleanup();
    canViewMl = true;
    render(
      <NuqsTestingAdapter>
        <ContactsListView />
      </NuqsTestingAdapter>,
    );
    expect(
      screen.getByRole("columnheader", { name: "columns.clvValue" }),
    ).toBeInTheDocument();
    expect(screen.getByText("£1,241.50")).toBeInTheDocument();
  });

  it("wires the CLV segment URL filter into the contact query", () => {
    render(
      <NuqsTestingAdapter searchParams="?clvSegment=high_value_active">
        <ContactsListView />
      </NuqsTestingAdapter>,
    );

    expect(lastFilters?.clvSegment).toBe("high_value_active");
  });
});
