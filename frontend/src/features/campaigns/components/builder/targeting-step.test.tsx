import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { afterEach, describe, expect, it, vi } from "vitest";

import campaignsEn from "../../../../../messages/en/campaigns.json";
import hintsEn from "../../../../../messages/en/hints.json";
import insightsEn from "../../../../../messages/en/insights.json";
import { initialDraft } from "@/features/campaigns/lib/campaign-draft";

const mocks = vi.hoisted(() => ({
  canRank: true,
  ready: true,
  model: {
    modelName: "crm_uplift",
    version: "uplift-1",
    provenance: "semi_synthetic",
  },
}));

vi.mock("@/features/session/components/can", () => ({
  useCan: () => mocks.canRank,
}));

vi.mock("@/features/insights/hooks/use-scoring", () => ({
  useUpliftReadiness: () => ({
    ready: mocks.ready,
    model: mocks.model,
    isPending: false,
  }),
}));

const { TargetingStep } =
  await import("@/features/campaigns/components/builder/targeting-step");

function renderStep(draft = initialDraft(), onChange = vi.fn()) {
  render(
    <NextIntlClientProvider
      locale="en"
      messages={{
        campaigns: campaignsEn,
        hints: hintsEn,
        insights: insightsEn,
      }}
    >
      <TargetingStep draft={draft} onChange={onChange} />
    </NextIntlClientProvider>,
  );
  return onChange;
}

afterEach(() => {
  cleanup();
  mocks.canRank = true;
  mocks.ready = true;
});

describe("TargetingStep expected value mode", () => {
  it("offers and selects top expected value when uplift scores are ready", () => {
    const onChange = renderStep();

    const option = screen.getByRole("radio", {
      name: new RegExp(
        campaignsEn.builder.targeting.modes.top_expected_value.title,
      ),
    });
    expect(option).not.toBeDisabled();
    expect(option).toHaveTextContent(
      campaignsEn.builder.targeting.modes.top_expected_value.description,
    );

    fireEvent.click(option);
    expect(onChange).toHaveBeenCalledWith({
      targetingMode: "top_expected_value",
    });
  });

  it("explains the formula, shows the model provenance and keeps the share slider", () => {
    renderStep({
      ...initialDraft(),
      targetingMode: "top_expected_value",
      targetingShareBps: 2500,
    });

    expect(
      screen.getByRole("radio", {
        name: new RegExp(
          campaignsEn.builder.targeting.modes.top_expected_value.title,
        ),
      }),
    ).toHaveAttribute("aria-checked", "true");
    expect(
      screen.getByText(campaignsEn.builder.targeting.expectedValueFormula),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Scores from crm_uplift uplift-1"),
    ).toBeInTheDocument();
    expect(
      screen.getByText(insightsEn.scoring.provenance.semiSynthetic),
    ).toBeInTheDocument();
    expect(screen.getByRole("slider")).toHaveValue("2500");
  });

  it("keeps top expected value disabled until uplift scores are ready", () => {
    mocks.ready = false;
    renderStep();

    expect(
      screen.getByRole("radio", {
        name: new RegExp(
          campaignsEn.builder.targeting.modes.top_expected_value.title,
        ),
      }),
    ).toBeDisabled();
    expect(
      screen.getByText(campaignsEn.builder.targeting.uplift.notReadyExpected),
    ).toBeInTheDocument();
  });
});
