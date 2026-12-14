const DAY_MS = 24 * 60 * 60 * 1000;

/** A session that has run past this is not ended by a plain **Clock out**: Hatch asks when it ended. */
export const LONG_SESSION_MS = DAY_MS;

/** **Started earlier?** is offered while the session is younger than this. */
export const JUST_STARTED_MS = 10 * 60 * 1000;

/**
 * The latest moment at or before `now` whose local time is `hhmm` ("09:30", as a time input gives it): today,
 * or yesterday where that time is still ahead of now. Always within 24 hours back, which is as far as Hatch lets
 * a start or an end be moved. Null where `hhmm` is not a time.
 */
export function atToday(hhmm: string, now: Date): Date | null {
  const found = /^(\d{1,2}):(\d{2})$/.exec(hhmm.trim());
  if (!found) return null;
  const hours = Number(found[1]);
  const minutes = Number(found[2]);
  if (hours > 23 || minutes > 59) return null;

  const at = new Date(now);
  at.setHours(hours, minutes, 0, 0);
  if (at.getTime() > now.getTime()) at.setDate(at.getDate() - 1);
  return at;
}

/** A moment as a time input holds it, in local time: "09:30". */
export function toHhmm(at: Date): string {
  return `${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`;
}

/** A moment as a `datetime-local` input holds it, in local time: "2026-12-05T09:30". */
export function toLocalInput(at: Date): string {
  const day = `${at.getFullYear()}-${String(at.getMonth() + 1).padStart(2, '0')}-${String(at.getDate()).padStart(2, '0')}`;
  return `${day}T${toHhmm(at)}`;
}

/** The moment a `datetime-local` value names, in local time; null where it is not one. */
export function fromLocalInput(value: string): Date | null {
  const found = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(value);
  if (!found) return null;
  const [year, month, day, hours, minutes] = found.slice(1).map(Number);
  const at = new Date(year, month - 1, day, hours, minutes, 0, 0);
  return Number.isNaN(at.getTime()) ? null : at;
}

/** How long a session has run at `now`, in whole milliseconds, never below nothing. */
export function runMs(startedAt: string, now: Date): number {
  return Math.max(0, now.getTime() - Date.parse(startedAt));
}

/** Whether a session that started at `startedAt` has run past 24 hours at `now`. */
export const ranOver24Hours = (startedAt: string, now: Date): boolean => runMs(startedAt, now) > LONG_SESSION_MS;

/** The latest a session started at `startedAt` may end at `now`: now, or 24 hours after the start, whichever is first. */
export function latestEnd(startedAt: string, now: Date): Date {
  return new Date(Math.min(now.getTime(), Date.parse(startedAt) + LONG_SESSION_MS));
}

/** A length as hours and minutes, floored to the minute: "0h 4m", "2h 5m". */
export function hoursMinutes(ms: number): string {
  const minutes = Number.isFinite(ms) && ms > 0 ? Math.floor(ms / 60_000) : 0;
  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}
