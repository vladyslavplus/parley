import { describe, expect, it } from "vitest";

import { matchProxyRoute } from "@/lib/bff/proxy-allow-list";

describe("model evaluation proxy route", () => {
  it("allows a model version and refuses dot segments and other methods", () => {
    const segments = (version: string) => [
      "insights",
      "models",
      version,
      "evaluation",
    ];
    expect(
      matchProxyRoute("GET", segments("crm_uplift-20261210-abcdef0")),
    ).toEqual({ kind: "allowed" });
    expect(matchProxyRoute("GET", segments(".."))).toEqual({
      kind: "not-found",
    });
    expect(matchProxyRoute("GET", segments("a/b"))).toEqual({
      kind: "not-found",
    });
    expect(matchProxyRoute("POST", segments("crm_uplift-1"))).toEqual({
      kind: "method-not-allowed",
      allowed: ["GET"],
    });
  });
});

describe("campaign lifecycle proxy routes", () => {
  const id = "11111111-2222-3333-4444-555555555555";
  it.each([
    ["DELETE", ["campaigns", id]],
    ["POST", ["campaigns", id, "cancel"]],
    ["POST", ["campaigns", id, "pause"]],
    ["POST", ["campaigns", id, "resume"]],
    ["POST", ["campaigns", id, "copy"]],
    ["PUT", ["campaigns", id, "schedule"]],
  ] as const)("allows %s %s", (method, segments) => {
    expect(matchProxyRoute(method, [...segments])).toEqual({ kind: "allowed" });
  });

  it("refuses other methods and non-GUID campaign ids", () => {
    expect(matchProxyRoute("GET", ["campaigns", id, "pause"])).toEqual({
      kind: "method-not-allowed",
      allowed: ["POST"],
    });
    expect(
      matchProxyRoute("POST", ["campaigns", "not-a-guid", "copy"]),
    ).toEqual({ kind: "not-found" });
  });
});

describe("suppression and delivery webhook proxy routes", () => {
  const id = "11111111-2222-3333-4444-555555555555";

  it.each([
    ["GET", ["suppressions"]],
    ["POST", ["suppressions"]],
    ["DELETE", ["suppressions", id]],
    ["GET", ["campaigns", "delivery-webhook"]],
    ["POST", ["campaigns", "delivery-webhook", "rotate"]],
    ["PUT", ["campaigns", "delivery-webhook"]],
    ["DELETE", ["campaigns", "delivery-webhook"]],
  ] as const)("allows %s %s", (method, segments) => {
    expect(matchProxyRoute(method, [...segments])).toEqual({ kind: "allowed" });
  });

  it("refuses unknown methods and non-GUID suppression ids", () => {
    expect(matchProxyRoute("PUT", ["suppressions"])).toEqual({
      kind: "method-not-allowed",
      allowed: ["GET", "POST"],
    });
    expect(matchProxyRoute("DELETE", ["suppressions", "not-a-guid"])).toEqual({
      kind: "not-found",
    });
  });
});

describe("saved views and bulk action proxy routes", () => {
  const id = "11111111-2222-3333-4444-555555555555";

  it.each([
    ["POST", ["contacts", "bulk-tags"]],
    ["POST", ["contacts", "bulk-tags", "remove"]],
    ["POST", ["segments", id, "members"]],
    ["GET", ["saved-views"]],
    ["POST", ["saved-views"]],
    ["PUT", ["saved-views", id]],
    ["DELETE", ["saved-views", id]],
  ] as const)("allows %s %s", (method, segments) => {
    expect(matchProxyRoute(method, [...segments])).toEqual({ kind: "allowed" });
  });

  it("refuses other methods and non-GUID saved view or segment ids", () => {
    expect(matchProxyRoute("GET", ["contacts", "bulk-tags"])).toEqual({
      kind: "method-not-allowed",
      allowed: ["POST"],
    });
    expect(matchProxyRoute("PATCH", ["saved-views"])).toEqual({
      kind: "method-not-allowed",
      allowed: ["GET", "POST"],
    });
    expect(matchProxyRoute("PUT", ["saved-views", "not-a-guid"])).toEqual({
      kind: "not-found",
    });
    expect(
      matchProxyRoute("POST", ["segments", "not-a-guid", "members"]),
    ).toEqual({ kind: "not-found" });
  });
});
