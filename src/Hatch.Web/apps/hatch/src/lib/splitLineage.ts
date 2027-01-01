/*
  What a ticket says of the splits it was part of: where the rest of it waits,
  or what it was split from. One line for each split, oldest first.

  Pure, and it reads only what the server sent. `otherKey` is null where the
  reader may not see the other half, and then the line says only that it exists.
*/
import type { SplitLineage } from '../types';

export interface SplitLine {
  /** The whole sentence, with the key in it where there is one. */
  text: string;
  /** The words before the other half's key, or the whole sentence where it is not named. */
  before: string;
  /** The other half's key, to link; null where the reader may not see it. */
  key: string | null;
  /** The words after the key; empty where it is not named. */
  after: string;
}

/** `30 December`, read in UTC; the string itself where it is not a day. */
export function day(at: string): string {
  const date = new Date(at);
  if (Number.isNaN(date.getTime())) return at;

  return date.toLocaleDateString('en-GB', { day: 'numeric', month: 'long', timeZone: 'UTC' });
}

export function splitLines(lineage: readonly SplitLineage[] | undefined | null): SplitLine[] {
  return (lineage ?? []).map((split) => {
    const [before, after] =
      split.kind === 'to'
        ? [`Split on ${day(split.at)}. The rest waits in `, '.']
        : ['Split from ', '.'];

    if (split.otherKey === null) {
      const text = `${before}a ticket you cannot see${after}`;
      return { text, before: text, key: null, after: '' };
    }

    return { text: `${before}${split.otherKey}${after}`, before, key: split.otherKey, after };
  });
}
