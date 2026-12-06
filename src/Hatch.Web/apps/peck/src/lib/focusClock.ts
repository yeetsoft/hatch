import type { ShownList } from '../keep';
import { elapsed, type Stretch } from '../keep/stretch';
import { resolveTodo } from './todoRef';

/**
 * Whole seconds as a clock: `0:00`, `18:42`, and `1:05:09` from the first hour.
 * A number that is not a time (negative, or not finite) reads as `0:00`.
 */
export function clockWords(seconds: number): string {
  const whole = Number.isFinite(seconds) && seconds > 0 ? Math.floor(seconds) : 0;
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor((whole % 3600) / 60);
  const rest = String(whole % 60).padStart(2, '0');
  if (hours < 1) return `${minutes}:${rest}`;
  return `${hours}:${String(minutes).padStart(2, '0')}:${rest}`;
}

/** The two numbers the clock card draws, in whole seconds. */
export type Clock = { sitting: number; total: number };

/**
 * What the card reads at `at` (ms since the epoch). `banked` is what earlier stretches of this sitting
 * queued; `counted` is the todo's own count, which already holds every queued piece, so `banked` is
 * never added to the total. `stretch` is the one running for this todo, if any. The running seconds are
 * read from its start time on each call, never counted, so a locked phone loses none of them.
 */
export function readClock({ stretch, banked, counted, at }: { stretch: Stretch | undefined; banked: number; counted: number; at: number }): Clock {
  const running = stretch ? elapsed(stretch, at) : 0;
  const safe = (seconds: number) => (Number.isFinite(seconds) && seconds > 0 ? Math.floor(seconds) : 0);
  return { sitting: safe(banked) + running, total: safe(counted) + running };
}

/**
 * The stretch, only where it is open on the todo with this key: by its key or, for a todo made here and
 * since sent, by the id of its make. Anything else belongs to another screen.
 */
export function stretchOn(stretch: Stretch | undefined, list: ShownList | undefined, key: string): Stretch | undefined {
  if (!stretch || !list || stretch.list !== list.key) return undefined;
  if (stretch.todo === key) return stretch;
  return resolveTodo(list, stretch.todo)?.key === key ? stretch : undefined;
}
