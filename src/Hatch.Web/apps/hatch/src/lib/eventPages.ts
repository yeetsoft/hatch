/* How the trail's pages merge, replace, and know whether an older one
   exists - decidable with no DOM, the way stall.ts is apart from StallPanel.

   `IssueEvent[]` is always kept in the server's own order: `at` descending,
   then `id` descending. */

import type { IssueEvent } from '../types';

function compareEvents(a: IssueEvent, b: IssueEvent): number {
  return Date.parse(b.at) - Date.parse(a.at) || b.id - a.id;
}

/** `shown` and a freshly read `page`, unioned by id and put back in the server's order. */
export function mergeEvents(shown: IssueEvent[], page: IssueEvent[]): IssueEvent[] {
  const byId = new Map(shown.map((event) => [event.id, event]));
  for (const event of page) byId.set(event.id, event);
  return [...byId.values()].sort(compareEvents);
}

/** Whether `page` was full - there may be another page behind it. */
export function hasOlder(page: IssueEvent[], limit: number): boolean {
  return page.length >= limit;
}

/**
 * The refresh loop's own merge, `page` always being the newest page.
 *
 * Where `page` shares an id with `shown` - or `shown` is empty - every row
 * already drawn is still reachable from the newest page, so it is
 * `mergeEvents`. Where it shares none and `page` was full, enough events have
 * landed since the last read that a gap opened behind it: rows between what
 * was shown and what just came back are missing from both, and merging would
 * draw the two sides as if nothing were between them. `page` alone is the
 * only honest answer there, even though it drops the older rows already
 * drawn - a "Show older events" press reads them back.
 */
export function refreshEvents(shown: IssueEvent[], page: IssueEvent[], limit: number): IssueEvent[] {
  const shares = page.some((event) => shown.some((already) => already.id === event.id));
  if (shown.length === 0 || shares || !hasOlder(page, limit)) return mergeEvents(shown, page);
  return page;
}

/** The id of the last (oldest) shown event - the `before` of the next older read, or null off an empty list. */
export function olderCursor(shown: IssueEvent[]): number | null {
  return shown.length === 0 ? null : shown[shown.length - 1].id;
}
