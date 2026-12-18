import { describe, expect, it } from "vitest";

import { LIMITS } from "@/constants/limits";
import {
  campaignRefetchInterval,
  hasDelivery,
  shouldPollProgress,
  summarizeProgress,
} from "@/features/campaigns/progress/progress-state";

describe("delivery progress", () => {
  it("counts everything that left the queue as processed", () => {
    const summary = summarizeProgress({
      total: 40,
      queued: 10,
      sent: 24,
      failed: 2,
      unknown: 1,
      suppressed: 3,
    });
    expect(summary.processed).toBe(30);
    expect(summary.percent).toBe(75);
  });

  it("reads string numbers and an empty plan", () => {
    expect(
      summarizeProgress({
        total: "0",
        queued: "0",
        sent: "0",
        failed: "0",
        unknown: "0",
        suppressed: "0",
      }).percent,
    ).toBe(0);
  });

  it("polls only while sending", () => {
    expect(shouldPollProgress("sending")).toBe(true);
    expect(shouldPollProgress("paused")).toBe(false);
    expect(shouldPollProgress("completed")).toBe(false);
    expect(shouldPollProgress("failed")).toBe(false);
    expect(shouldPollProgress(undefined)).toBe(false);
  });

  it("shows a delivery only once sending has begun", () => {
    expect(hasDelivery("draft")).toBe(false);
    expect(hasDelivery("ready")).toBe(false);
    expect(hasDelivery("sending")).toBe(true);
    expect(hasDelivery("paused")).toBe(true);
    expect(hasDelivery("completed")).toBe(true);
    expect(hasDelivery("failed")).toBe(true);
    expect(hasDelivery("cancelled")).toBe(true);
  });
});

describe("campaign refetch interval", () => {
  const NOW = Date.parse("2026-12-18T10:00:00Z");
  const iso = (offsetMs: number) => new Date(NOW + offsetMs).toISOString();

  it("does not poll without data", () => {
    expect(campaignRefetchInterval(undefined, NOW)).toBe(false);
  });

  it("polls a sending campaign at the progress pace", () => {
    expect(campaignRefetchInterval({ status: "sending" }, NOW)).toBe(
      LIMITS.campaignProgressPollMs,
    );
  });

  it("polls a ready campaign at the progress pace when its send is due or past", () => {
    expect(
      campaignRefetchInterval(
        { status: "ready", scheduledAt: iso(-60_000) },
        NOW,
      ),
    ).toBe(LIMITS.campaignProgressPollMs);
    expect(
      campaignRefetchInterval({ status: "ready", scheduledAt: iso(0) }, NOW),
    ).toBe(LIMITS.campaignProgressPollMs);
  });

  it("polls a ready campaign at its remaining delay while the send is near", () => {
    expect(
      campaignRefetchInterval(
        { status: "ready", scheduledAt: iso(5_000) },
        NOW,
      ),
    ).toBe(5_000);
  });

  it("caps the poll interval for a far-future scheduled send", () => {
    expect(
      campaignRefetchInterval(
        { status: "ready", scheduledAt: iso(10 * 60_000) },
        NOW,
      ),
    ).toBe(LIMITS.campaignScheduledPollMaxMs);
  });

  it("does not poll a ready campaign without a valid schedule", () => {
    expect(
      campaignRefetchInterval({ status: "ready", scheduledAt: null }, NOW),
    ).toBe(false);
    expect(
      campaignRefetchInterval(
        { status: "ready", scheduledAt: "not-a-date" },
        NOW,
      ),
    ).toBe(false);
  });

  it("does not poll paused or completed campaigns", () => {
    expect(
      campaignRefetchInterval(
        { status: "paused", scheduledAt: iso(5_000) },
        NOW,
      ),
    ).toBe(false);
    expect(campaignRefetchInterval({ status: "completed" }, NOW)).toBe(false);
  });
});
