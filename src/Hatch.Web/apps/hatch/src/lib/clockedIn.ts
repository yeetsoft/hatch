import { getRunningWorkSession } from '../api/client';

/** Peck's note form: a page of another app, so the mark opens it as a plain anchor. */
export const NOTE_PATH = '/peck/note';

/**
 * The one read: when the person's running work session started, as milliseconds, or null.
 * Null for no session, an ended one, an answer that is not a session, a start that is not a date, and every
 * failure - a refusal included, which is what a key or a person without a role is given.
 */
export async function readRunning(): Promise<number | null> {
  try {
    const answer: unknown = await getRunningWorkSession();
    const session = (answer as { session?: unknown } | null)?.session;
    if (typeof session !== 'object' || session === null) return null;
    const { startedAt, endedAt } = session as { startedAt?: unknown; endedAt?: unknown };
    if (endedAt !== null) return null;
    if (typeof startedAt !== 'string') return null;
    const start = Date.parse(startedAt);
    return Number.isFinite(start) ? start : null;
  } catch {
    // Deliberately silent - the bar is not where a fetch failure is announced.
    return null;
  }
}

/** The time so far, as Peck's bar writes it: `2h 5m`. Floors to the minute; a start in the future reads `0h 0m`. */
export function clockedInWords(startedAt: number, now: number): string {
  const ms = now - startedAt;
  const minutes = Number.isFinite(ms) && ms > 0 ? Math.floor(ms / 60_000) : 0;
  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}
