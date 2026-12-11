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
