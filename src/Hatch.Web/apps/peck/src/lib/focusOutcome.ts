/**
 * What Focus leaves for the list it closes to: how many todos were done in
 * focus, for the list to say in one line. Kept in memory for the one hop
 * between two screens, never written anywhere, so a reload forgets it.
 */
export type FocusOutcome = { list: string; done: number };

let outcome: FocusOutcome | null = null;

/** Leaves the outcome for `list`, replacing any left before. */
export function setOutcome(next: FocusOutcome): void {
  outcome = next;
}

/** The outcome left for `list`, without taking it: a screen may draw twice before it clears. Null for another list's. */
export function peekOutcome(list: string): FocusOutcome | null {
  return outcome !== null && outcome.list === list ? outcome : null;
}

/** Forgets any outcome left. */
export function clearOutcome(): void {
  outcome = null;
}

/** `3 done in focus · 2 left above the line`, saying `none` and `nothing` where there are none. */
export function outcomeWords(done: number, left: number): string {
  return `${done === 0 ? 'none' : done} done in focus · ${left === 0 ? 'nothing' : left} left above the line`;
}
