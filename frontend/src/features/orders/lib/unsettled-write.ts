import { toApiError } from "@/lib/errors";

// A write whose answer never arrived (no connection, server failure) may still
// have been applied, so its attempt keeps the Idempotency-Key for the retry.
// Any answer the server did give ends the attempt.
export function isUnsettledWrite(error: unknown): boolean {
  const { kind } = toApiError(error);
  return kind === "network" || kind === "server";
}
