import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { useForm, type UseFormReturn } from "react-hook-form";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { SegmentFilterFields } from "@/features/campaigns/components/segment-filter-fields";
import {
  createEmptyGroup,
  type SegmentGroupFormValues,
} from "@/features/campaigns/lib/segment-definition";
import type { SegmentFormValues } from "@/features/campaigns/schemas/segment-schema";

const defaultCustomFields = () => [
  {
    id: "cf-note",
    entityType: "contact",
    key: "note",
    label: "Note",
    fieldType: "text",
    options: [],
    isRequired: false,
    position: 0,
    archivedAt: null,
  },
  {
    id: "cf-score",
    entityType: "contact",
    key: "score",
    label: "Score",
    fieldType: "number",
    options: [],
    isRequired: false,
    position: 1,
    archivedAt: null,
  },
  {
    id: "cf-joined",
    entityType: "contact",
    key: "joined_at",
    label: "Joined",
    fieldType: "date",
    options: [],
    isRequired: false,
    position: 2,
    archivedAt: null,
  },
  {
    id: "cf-vip",
    entityType: "contact",
    key: "vip",
    label: "VIP",
    fieldType: "boolean",
    options: [],
    isRequired: false,
    position: 3,
    archivedAt: null,
  },
  {
    id: "cf-tier",
    entityType: "contact",
    key: "tier",
    label: "Tier",
    fieldType: "select",
    options: ["gold", "silver"],
    isRequired: false,
    position: 4,
    archivedAt: null,
  },
  {
    id: "cf-legacy",
    entityType: "contact",
    key: "legacy",
    label: "Legacy",
    fieldType: "text",
    options: [],
    isRequired: false,
    position: 5,
    archivedAt: "2026-01-01T00:00:00Z",
  },
];

const mocks = vi.hoisted(() => ({
  customFields: [] as Array<Record<string, unknown>>,
}));

vi.mock("next-intl", () => ({
  useTranslations: () => (key: string) => key,
}));

vi.mock("@/features/crm/components/owner-picker", () => ({
  OwnerPicker: () => null,
}));

vi.mock("@/features/crm/hooks/use-tags", () => ({
  useTags: () => ({
    data: { items: [{ id: "tag-1", name: "VIP" }] },
  }),
}));

vi.mock("@/features/crm/hooks/use-owners", () => ({
  useOwners: () => ({ data: { items: [] } }),
}));

vi.mock("@/features/crm/hooks/use-custom-fields", () => ({
  useCustomFields: () => ({ data: mocks.customFields }),
}));

vi.mock("@/features/deals/hooks/use-pipelines", () => ({
  usePipelines: () => ({
    data: [{ id: "pipeline-1", name: "Sales", isDefault: true }],
    isPending: false,
  }),
  usePipeline: () => ({
    data: {
      id: "pipeline-1",
      stages: [
        { id: "stage-2", name: "Negotiation", position: 2 },
        { id: "stage-1", name: "Lead", position: 1 },
      ],
    },
    isPending: false,
  }),
}));

function Harness({
  initialRoot,
  onForm,
}: {
  initialRoot?: SegmentGroupFormValues;
  onForm: (form: UseFormReturn<SegmentFormValues>) => void;
}) {
  const form = useForm<SegmentFormValues>({
    defaultValues: {
      name: "",
      root: initialRoot ?? createEmptyGroup(),
    },
  });
  onForm(form);
  return <SegmentFilterFields form={form} />;
}

function renderFields(initialRoot?: SegmentGroupFormValues) {
  const captured: { form: UseFormReturn<SegmentFormValues> | null } = {
    form: null,
  };
  render(
    <Harness
      initialRoot={initialRoot}
      onForm={(form) => {
        captured.form = form;
      }}
    />,
  );
  return captured;
}

async function chooseComboboxOption(comboboxName: string, optionName: string) {
  const trigger = screen.getByRole("combobox", { name: comboboxName });
  trigger.focus();
  fireEvent.keyDown(trigger, { key: "Enter" });
  const option = await screen.findByRole("option", { name: optionName });
  fireEvent.click(option);
  await waitFor(() => {
    expect(screen.queryByRole("option", { name: optionName })).toBeNull();
  });
}

async function openComboboxOptions(comboboxName: string) {
  const trigger = screen.getByRole("combobox", { name: comboboxName });
  trigger.focus();
  fireEvent.keyDown(trigger, { key: "Enter" });
  await screen.findByRole("listbox");
  return screen.getByRole("listbox");
}

beforeEach(() => {
  mocks.customFields = defaultCustomFields();
});

afterEach(() => {
  cleanup();
});

describe("SegmentFilterFields groups", () => {
  it("toggles between matching all and matching any rules", () => {
    const captured = renderFields();
    const root = () => captured.form!.getValues("root");

    expect(root().match).toBe("all");
    expect(
      screen.getByRole("button", { name: "group.matchAll" }),
    ).toHaveAttribute("aria-pressed", "true");

    fireEvent.click(screen.getByRole("button", { name: "group.matchAny" }));

    expect(root().match).toBe("any");
    expect(
      screen.getByRole("button", { name: "group.matchAny" }),
    ).toHaveAttribute("aria-pressed", "true");
  });

  it("adds and removes nested rule groups and hides add at max depth", () => {
    const captured = renderFields();
    const root = () => captured.form!.getValues("root");

    fireEvent.click(screen.getByRole("button", { name: "group.add" }));

    expect(root().groups).toHaveLength(1);
    expect(root().groups[0].match).toBe("any");
    expect(
      screen.getAllByRole("button", { name: "group.remove" }),
    ).toHaveLength(1);

    let childRegions = screen.getAllByRole("region", {
      name: "group.childTitle",
    });
    expect(childRegions).toHaveLength(1);
    expect(
      within(childRegions[0]).getByRole("button", { name: "group.add" }),
    ).toBeInTheDocument();
    fireEvent.click(
      within(childRegions[0]).getByRole("button", { name: "group.add" }),
    );

    expect(root().groups[0].groups).toHaveLength(1);
    expect(root().groups[0].groups[0].match).toBe("all");
    expect(screen.getAllByRole("button", { name: "group.add" })).toHaveLength(
      3,
    );

    childRegions = screen.getAllByRole("region", {
      name: "group.childTitle",
    });
    expect(childRegions).toHaveLength(2);
    expect(
      within(childRegions[1]).getByRole("button", { name: "group.add" }),
    ).toBeInTheDocument();
    fireEvent.click(
      within(childRegions[1]).getByRole("button", { name: "group.add" }),
    );

    expect(root().groups[0].groups[0].groups).toHaveLength(1);
    expect(root().groups[0].groups[0].groups[0].match).toBe("any");

    childRegions = screen.getAllByRole("region", {
      name: "group.childTitle",
    });
    expect(childRegions).toHaveLength(3);
    expect(screen.getAllByRole("button", { name: "group.add" })).toHaveLength(
      3,
    );
    const addButtonOwnedBy = (region: HTMLElement) =>
      screen
        .getAllByRole("button", { name: "group.add" })
        .find((button) => button.closest("section") === region);
    expect(
      addButtonOwnedBy(screen.getByRole("region", { name: "group.rootTitle" })),
    ).toBeDefined();
    expect(addButtonOwnedBy(childRegions[0])).toBeDefined();
    expect(addButtonOwnedBy(childRegions[1])).toBeDefined();
    expect(
      within(childRegions[2]).queryByRole("button", { name: "group.add" }),
    ).toBeNull();

    expect(
      screen.getAllByRole("button", { name: "group.remove" }),
    ).toHaveLength(3);
    fireEvent.click(
      within(childRegions[2]).getByRole("button", { name: "group.remove" }),
    );

    expect(root().groups[0].groups[0].groups).toHaveLength(0);
    expect(screen.getAllByRole("button", { name: "group.add" })).toHaveLength(
      3,
    );

    childRegions = screen.getAllByRole("region", {
      name: "group.childTitle",
    });
    expect(childRegions).toHaveLength(2);
    fireEvent.click(
      within(childRegions[1]).getByRole("button", { name: "group.remove" }),
    );

    expect(root().groups[0].groups).toHaveLength(0);
    expect(
      screen.getAllByRole("button", { name: "group.remove" }),
    ).toHaveLength(1);

    fireEvent.click(screen.getByRole("button", { name: "group.remove" }));

    expect(root().groups).toHaveLength(0);
    expect(screen.getAllByRole("button", { name: "group.add" })).toHaveLength(
      1,
    );
    expect(
      screen.queryByRole("button", { name: "group.remove" }),
    ).not.toBeInTheDocument();
  });
});

describe("SegmentFilterFields segment and deal filters", () => {
  it("toggles RFM, uplift, CLV and deal stage pills", () => {
    const captured = renderFields();
    const root = () => captured.form!.getValues("root");

    const rfmPill = screen.getByRole("button", {
      name: "segments.champions",
    });
    expect(rfmPill).toHaveAttribute("aria-pressed", "false");
    fireEvent.click(rfmPill);
    expect(root().rfmSegments).toEqual(["champions"]);
    expect(rfmPill).toHaveAttribute("aria-pressed", "true");
    fireEvent.click(rfmPill);
    expect(root().rfmSegments).toEqual([]);

    const upliftPill = screen.getByRole("button", {
      name: "scoring.upliftSegments.persuadable",
    });
    fireEvent.click(upliftPill);
    expect(root().upliftSegments).toEqual(["persuadable"]);

    const clvPill = screen.getByRole("button", {
      name: "scoring.clvSegments.highValueAtRisk",
    });
    fireEvent.click(clvPill);
    expect(root().clvSegments).toEqual(["high_value_at_risk"]);

    const stagePill = screen.getByRole("button", { name: "Negotiation" });
    fireEvent.click(stagePill);
    expect(root().dealStageIds).toEqual(["stage-2"]);
    expect(stagePill).toHaveAttribute("aria-pressed", "true");
  });

  it("shows a removable chip for a selected deal stage that no longer exists", () => {
    const initialRoot = {
      ...createEmptyGroup(),
      dealStageIds: ["missing-stage"],
    };
    const captured = renderFields(initialRoot);
    const root = () => captured.form!.getValues("root");

    const label = screen.getByText("unknownDealStage");
    const chip = label.parentElement;
    expect(chip).not.toBeNull();
    expect(
      within(chip!).getByRole("button", { name: "removeValue" }),
    ).toBeInTheDocument();
    expect(root().dealStageIds).toEqual(["missing-stage"]);

    fireEvent.click(within(chip!).getByRole("button", { name: "removeValue" }));

    expect(root().dealStageIds).toEqual([]);
    expect(screen.queryByText("unknownDealStage")).toBeNull();
  });
});

describe("SegmentFilterFields custom fields", () => {
  it("adds rows with field-type-aware operators and value controls", async () => {
    const captured = renderFields();
    const rows = () => captured.form!.getValues("root").customFields;

    fireEvent.click(screen.getByRole("button", { name: "customFieldRow.add" }));
    expect(rows()).toHaveLength(1);
    expect(rows()[0]).toMatchObject({ key: "", operator: "", value: "" });

    await chooseComboboxOption("customFieldRow.field", "Note");
    expect(rows()[0]).toMatchObject({
      key: "note",
      operator: "eq",
      value: "",
    });
    const textValue = screen.getByLabelText("customFieldRow.value");
    expect(textValue).toHaveAttribute("type", "text");

    const operatorListbox = await openComboboxOptions(
      "customFieldRow.operator",
    );
    expect(
      within(operatorListbox).getByRole("option", {
        name: "customFieldOperators.contains",
      }),
    ).toBeInTheDocument();
    expect(
      within(operatorListbox).queryByRole("option", {
        name: "customFieldOperators.gt",
      }),
    ).toBeNull();
    fireEvent.keyDown(operatorListbox, { key: "Escape" });

    await chooseComboboxOption(
      "customFieldRow.operator",
      "customFieldOperators.contains",
    );
    fireEvent.change(screen.getByLabelText("customFieldRow.value"), {
      target: { value: "hello" },
    });
    expect(rows()[0]).toMatchObject({
      key: "note",
      operator: "contains",
      value: "hello",
    });

    await chooseComboboxOption("customFieldRow.field", "Score");
    expect(rows()[0]).toMatchObject({
      key: "score",
      operator: "eq",
      value: "",
    });
    const numberValue = screen.getByLabelText("customFieldRow.value");
    expect(numberValue).toHaveAttribute("type", "number");
    expect(numberValue).toHaveAttribute("step", "any");

    const numberOperatorListbox = await openComboboxOptions(
      "customFieldRow.operator",
    );
    expect(
      within(numberOperatorListbox).getByRole("option", {
        name: "customFieldOperators.gte",
      }),
    ).toBeInTheDocument();
    expect(
      within(numberOperatorListbox).queryByRole("option", {
        name: "customFieldOperators.contains",
      }),
    ).toBeNull();
    fireEvent.keyDown(numberOperatorListbox, { key: "Escape" });

    await chooseComboboxOption("customFieldRow.field", "Joined");
    expect(rows()[0]).toMatchObject({
      key: "joined_at",
      operator: "eq",
      value: "",
    });
    expect(screen.getByLabelText("customFieldRow.value")).toHaveAttribute(
      "type",
      "date",
    );

    await chooseComboboxOption("customFieldRow.field", "VIP");
    expect(rows()[0]).toMatchObject({ key: "vip", operator: "eq", value: "" });
    const booleanValue = screen.getByRole("combobox", {
      name: "customFieldRow.value",
    });
    booleanValue.focus();
    fireEvent.keyDown(booleanValue, { key: "Enter" });
    await screen.findByRole("option", { name: "customFieldRow.no" });
    fireEvent.click(screen.getByRole("option", { name: "customFieldRow.no" }));
    await waitFor(() => expect(rows()[0].value).toBe("false"));

    await chooseComboboxOption("customFieldRow.field", "Tier");
    expect(rows()[0]).toMatchObject({ key: "tier", operator: "eq", value: "" });
    const selectValue = screen.getByRole("combobox", {
      name: "customFieldRow.value",
    });
    selectValue.focus();
    fireEvent.keyDown(selectValue, { key: "Enter" });
    await screen.findByRole("option", { name: "gold" });
    expect(screen.getByRole("option", { name: "silver" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("option", { name: "gold" }));
    await waitFor(() => expect(rows()[0].value).toBe("gold"));

    fireEvent.click(
      screen.getByRole("button", { name: "customFieldRow.remove" }),
    );
    expect(rows()).toHaveLength(0);
  });

  it("hides the value input for is_set and is_not_set operators", async () => {
    const initialRoot = {
      ...createEmptyGroup(),
      customFields: [
        { id: "row-1", key: "note", operator: "eq", value: "hello" },
      ],
    };
    const captured = renderFields(initialRoot);

    expect(screen.getByLabelText("customFieldRow.value")).toHaveValue("hello");

    await chooseComboboxOption(
      "customFieldRow.operator",
      "customFieldOperators.isSet",
    );
    expect(captured.form!.getValues("root").customFields[0].operator).toBe(
      "is_set",
    );
    expect(screen.queryByLabelText("customFieldRow.value")).toBeNull();

    await chooseComboboxOption(
      "customFieldRow.operator",
      "customFieldOperators.isNotSet",
    );
    expect(captured.form!.getValues("root").customFields[0].operator).toBe(
      "is_not_set",
    );
    expect(screen.queryByLabelText("customFieldRow.value")).toBeNull();
  });

  it("shows archived fields with a badge and disables add when no field is active", () => {
    mocks.customFields = defaultCustomFields();
    const initialRoot = {
      ...createEmptyGroup(),
      customFields: [
        { id: "row-1", key: "legacy", operator: "eq", value: "old" },
      ],
    };
    const captured = renderFields(initialRoot);

    expect(
      screen.getByRole("combobox", { name: "customFieldRow.field" }),
    ).toHaveTextContent("Legacy customFieldRow.archived");
    expect(
      screen.getByRole("button", { name: "customFieldRow.add" }),
    ).not.toBeDisabled();
    expect(captured.form!.getValues("root").customFields).toHaveLength(1);

    cleanup();
    mocks.customFields = defaultCustomFields().filter(
      (field) => field.archivedAt !== null,
    );
    renderFields();
    expect(
      screen.getByRole("button", { name: "customFieldRow.add" }),
    ).toBeDisabled();
    expect(screen.getByText("customFieldRow.noFields")).toBeInTheDocument();
  });
});
