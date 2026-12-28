/* The order every issue picker lists its rows in, the board's own and the
   server's alike.

   Its own module rather than a part of lib/issuePicker.ts: it reads what a key
   match is from lib/goTo.ts, which imports issuePicker.ts, so it cannot live
   there without an import cycle. */

import { keyMarks, squash } from './goTo';
import { compareIssueKeys, matchesPickerQuery, splitKey } from './issuePicker';
import type { IssueCard } from '../types';

/** What a row is ordered by. */
interface Ordered {
  key: string;
  activityAt?: string | null;
}

/** When a row's issue was last active, or before everything where unknown. */
function activity(row: Ordered): number {
  const at = row.activityAt ? Date.parse(row.activityAt) : Number.NaN;
  return Number.isNaN(at) ? -Infinity : at;
}

/**
 * The comparator for what is typed:
 *
 * 1. the issue whose whole key was typed (`HA-4`, `ha-4`, `ha4`);
 * 2. `home`'s issues, then every other project's together;
 * 3. key matches - what `keyMarks` calls one - then the rest;
 * 4. the most recently active first, an issue with no activity time last;
 * 5. the key, as `compareIssueKeys` orders it.
 *
 * With nothing typed, 1 and 3 match no row.
 */
export function comparePickerRows(typed: string, home?: string): (a: Ordered, b: Ordered) => number {
  const query = typed.trim();
  const whole = /\s/.test(query) ? '' : squash(query);
  const own = home?.toUpperCase();

  // The first three rules, each a yes (0) or a no (1).
  const ranks = (row: Ordered): number[] => [
    squash(row.key) === whole ? 0 : 1,
    own === undefined || splitKey(row.key)?.project === own ? 0 : 1,
    keyMarks(row.key, query) ? 0 : 1,
  ];

  return (a, b) => {
    const left = ranks(a);
    const right = ranks(b);
    for (let i = 0; i < left.length; i++) {
      if (left[i] !== right[i]) return left[i] - right[i];
    }

    const newer = activity(a);
    const older = activity(b);
    if (newer !== older) return newer > older ? -1 : 1;

    return compareIssueKeys(a.key, b.key, home);
  };
}

/**
 * The board's rows to draw: the candidates the query matches, in picker order.
 *
 * Sorts the array `filter` already copied - it must not mutate what it was
 * handed, because `board.issues` is state other things on the page are drawing
 * from.
 */
export function pickerRows(cards: IssueCard[], query: string, home?: string): IssueCard[] {
  return cards.filter((card) => matchesPickerQuery(card, query)).sort(comparePickerRows(query, home));
}
