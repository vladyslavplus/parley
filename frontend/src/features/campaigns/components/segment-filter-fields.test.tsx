import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useForm, type UseFormReturn } from "react-hook-form";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { SegmentFormValues } from "@/features/campaigns/schemas/segment-schema";
import { SegmentFilterFields } from "@/features/campaigns/components/segment-filter-fields";

vi.mock("next-intl", () => ({
  useTranslations: () => (key: string) => key,
}));

vi.mock("@/features/crm/components/owner-picker", () => ({
  OwnerPicker: () => null,
}));

vi.mock("@/features/crm/hooks/use-tags", () => ({
  useTags: () => ({ data: { items: [] } }),
}));

function Harness({
  onForm,
}: {
  onForm: (form: UseFormReturn<SegmentFormValues>) => void;
}) {
  const form = useForm<SegmentFormValues>({
    defaultValues: {
      name: "",
      ownerUserIds: [],
      countryCodes: [],
      tagIds: [],
      clvSegments: [],
      daysSinceLastOrder: "",
    },
  });
  onForm(form);
  return <SegmentFilterFields form={form} rfmSegments={[]} />;
}

afterEach(cleanup);

describe("SegmentFilterFields CLV segments", () => {
  it("toggles CLV segment pills into the form values", () => {
    const captured: {
      form: UseFormReturn<SegmentFormValues> | null;
    } = { form: null };
    render(<Harness onForm={(value) => (captured.form = value)} />);

    const pill = screen.getByRole("button", {
      name: "scoring.clvSegments.highValueAtRisk",
    });
    expect(pill).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(pill);
    expect(captured.form?.getValues("clvSegments")).toEqual([
      "high_value_at_risk",
    ]);
    expect(pill).toHaveAttribute("aria-pressed", "true");

    fireEvent.click(pill);
    expect(captured.form?.getValues("clvSegments")).toEqual([]);
    expect(pill).toHaveAttribute("aria-pressed", "false");
  });
});
