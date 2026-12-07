import { TITLE_MOST, TOO_LONG } from './captureLine';

/**
 * What the two titles of a split come to: nothing to do yet (one is empty), a sentence
 * for a title too long to keep, or the split. `rename` is the first's new title, null
 * where it stands as it was once trimmed; `second` is the second's title, trimmed.
 */
export type SplitOutcome = { kind: 'none' } | { kind: 'refused'; sentence: string } | { kind: 'split'; rename: string | null; second: string };

/**
 * What saving `first` and `second` over a todo titled `current` comes to. Both must have
 * a title once trimmed, and neither may pass `TITLE_MOST` (the same limit as the capture
 * bar's). Titles are single lines, so a newline typed or pasted into one counts as a space,
 * as it does everywhere else a title is typed.
 */
export function splitOutcome(current: string, first: string, second: string): SplitOutcome {
  const [one, two] = [first, second].map((title) => title.replace(/\s*[\r\n]+\s*/g, ' ').trim());
  if (one === '' || two === '') return { kind: 'none' };
  if (one.length > TITLE_MOST || two.length > TITLE_MOST) return { kind: 'refused', sentence: TOO_LONG };
  return { kind: 'split', rename: one === current.trim() ? null : one, second: two };
}
