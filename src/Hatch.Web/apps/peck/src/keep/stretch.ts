/**
 * The stretch of time the phone keeps while a todo is in focus: one at most,
 * opened on a todo and ended into the queue as a `time` change. Pure, with time
 * in ms since the epoch; the database and the queue are `keep`'s. Shaped like
 * `pickTimer.ts` and `resolveClash.ts`.
 */

/** A stretch shorter than this, in whole seconds, is dropped and never queued. */
export const MIN_SECONDS = 10;

/**
 * The one open stretch. `todo` is the key it was opened on, or, for a todo made
 * here, the id of its make. `banked` is the seconds of earlier stretches this
 * sitting that were queued, for a screen to add to what it counts.
 */
export type Stretch = { list: string; todo: string; startedAt: number; banked: number };

/** What a queued stretch carries: when it began, and the whole seconds it ran. */
export type Ran = { startedAt: string; ranSeconds: number };

export const begin = (list: string, todo: string, at: number, banked = 0): Stretch => ({ list, todo, startedAt: at, banked });

/** The whole seconds from the start to `at`; never negative. */
export const elapsed = (stretch: Stretch, at: number): number => Math.max(0, Math.floor((at - stretch.startedAt) / 1000));

/**
 * The moment a stretch ends: the one named, but no later than now and no
 * earlier than the start. A todo closed elsewhere ends at its `closedAt` (an
 * ISO time); one that does not parse counts as none.
 */
export function endAt({ closedAt, now }: { closedAt?: string | null; now: number }, stretch: Stretch): number {
  const parsed = closedAt ? Date.parse(closedAt) : Number.NaN;
  const named = Number.isNaN(parsed) ? now : parsed;
  return Math.min(now, Math.max(stretch.startedAt, named));
}

/**
 * Ends `stretch` at `end`. The change is null where it ran under `MIN_SECONDS`;
 * `banked` grows by what ran only where the change is made.
 */
export function cut(stretch: Stretch, end: number): { change: Ran | null; banked: number } {
  const ranSeconds = elapsed({ ...stretch }, end);
  if (ranSeconds < MIN_SECONDS) return { change: null, banked: stretch.banked };
  return { change: { startedAt: new Date(stretch.startedAt).toISOString(), ranSeconds }, banked: stretch.banked + ranSeconds };
}
