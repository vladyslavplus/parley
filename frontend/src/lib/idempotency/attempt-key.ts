// One confirmation of a write is one attempt. Every try of that attempt (for
// example a retry after a network error) sends the same Idempotency-Key, so
// the server can replay the stored answer instead of applying the write twice;
// a new confirmation gets a fresh key.
//
// An attempt is bound to its request content: `next(fingerprint)` with a
// different fingerprint than the running attempt starts a new attempt, because
// the server rejects a changed body sent under a key it has already seen.
export class AttemptKey {
  private current: string | null = null;
  private fingerprint: string | undefined;

  constructor(
    private readonly create: () => string = () => crypto.randomUUID(),
  ) {}

  // Key to send now: the one of the running attempt, or a new one.
  next(fingerprint?: string): string {
    if (this.current === null || this.fingerprint !== fingerprint) {
      this.current = this.create();
      this.fingerprint = fingerprint;
    }
    return this.current;
  }

  // The attempt ended for good (it succeeded, or the dialog was closed).
  finish(): void {
    this.current = null;
    this.fingerprint = undefined;
  }
}
