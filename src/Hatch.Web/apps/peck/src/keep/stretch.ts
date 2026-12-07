/**
 * The stretch of time the phone keeps while a todo is in focus: one at most,
 * opened on a todo and ended into the queue as a `time` change. Pure, with time
 * in ms since the epoch; the database and the queue are `keep`'s. Shaped like
 * `pickTimer.ts` and `resolveClash.ts`.
 */

/** A stretch shorter than this, in whole seconds, is dropped and never queued. */
export const MIN_SECONDS = 10;

/** A stretch that ran longer than this asks whether all of it counted, once it ends. */
export const LONG_SECONDS = 2 * 60 * 60;

/** Whether a stretch that ran `ranSeconds` asks before it is kept. */
export const asks = (ranSeconds: number): boolean => ranSeconds > LONG_SECONDS;

/**
 * The one open stretch. `todo` is the key it was opened on, or, for a todo made
 * here, the id of its make. `banked` is the seconds of earlier stretches this
 * sitting that were queued, for a screen to add to what it counts. `lastActiveAt`
 * is the last moment the person did something in focus on it; a stretch kept
 * before this was asked for has none, and reads as its own start.
 */
export type Stretch = { list: string; todo: string; startedAt: number; banked: number; lastActiveAt?: number };

/** What a queued stretch carries: when it began, and the whole seconds it ran. */
export type Ran = { startedAt: string; ranSeconds: number };

/**
 * A stretch that ran long, ended, and is waiting on an answer before any of it
 * is kept. `id` is its own, since more than one can wait at a time. Times are
 * ms since the epoch; `lastActiveAt` is clamped between `startedAt` and `endedAt`.
 */
export type Owed = { id: string; list: string; todo: string; startedAt: number; endedAt: number; lastActiveAt: number; ranSeconds: number };

/** What answering an owed stretch says counted: all of it, none, or up to a time between its start and its end. */
export type Answer = { kind: 'all' } | { kind: 'none' } | { kind: 'until'; at: number };

/** `value`, kept between `lo` and `hi`. */
const clampBetween = (value: number, lo: number, hi: number): number => Math.min(Math.max(value, lo), hi);

/** `lastActiveAt` for an owed stretch: the stretch's own, defaulting to its start, clamped to run from its start to `endedAt`. */
export const lastActiveFor = (stretch: Stretch, endedAt: number): number => clampBetween(stretch.lastActiveAt ?? stretch.startedAt, stretch.startedAt, endedAt);

/**
 * The whole seconds of `owed` that `answer` counts: all of what ran, none, or up
 * to the time named, clamped to the stretch and never above what ran. A count
 * under `MIN_SECONDS` is none.
 */
export function counted(owed: Owed, answer: Answer): number {
  if (answer.kind === 'none') return 0;
  if (answer.kind === 'all') return owed.ranSeconds;
  const at = clampBetween(answer.at, owed.startedAt, owed.endedAt);
  const seconds = Math.floor((at - owed.startedAt) / 1000);
  return seconds < MIN_SECONDS ? 0 : Math.min(seconds, owed.ranSeconds);
}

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
