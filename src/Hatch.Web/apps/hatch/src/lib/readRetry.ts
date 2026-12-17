/* Whether a read that failed is tried once more. A deploy stops one copy of
   Hatch a moment before the next answers, so a read that lands in the gap is
   refused or answered 502, 503 or 504 - and asking again a moment later works.
   Kept as a pure function, as draft.ts is, so the rule is testable with no
   network. */

/** How long the read waits before its one more try. */
export const READ_RETRY_DELAY_MS = 500;

/** The attempt either threw (what `fetch` does on a refused or reset connection)
    or was answered with a status. */
export type ReadOutcome = { threw: true } | { status: number };

const GATEWAY_STATUSES = new Set([502, 503, 504]);

/** Only a read is ever retried: a write that was answered 503 may have landed,
    and asking again would do it twice. A call the caller itself cancelled is
    not a failure to ride out. */
export function retriesRead(method: string, outcome: ReadOutcome, aborted = false): boolean {
  if (method.toUpperCase() !== 'GET' || aborted) return false;
  return 'threw' in outcome ? true : GATEWAY_STATUSES.has(outcome.status);
}
