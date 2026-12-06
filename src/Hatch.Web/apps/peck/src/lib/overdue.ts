import type { TodoFull } from '../keep/types';

const DATE_ONLY = /^\d{4}-\d{2}-\d{2}$/;

/**
 * Whether a due date has passed. A bare date (no time of day) is overdue once
 * its day is behind `now`'s, in UTC, the same as the rest of a due date is
 * read; one with a time is overdue the minute it has gone. A closed todo is
 * never overdue: it is done or dropped, not late.
 */
export function isOverdue(dueAt: string | null, state: TodoFull['state'], now: Date): boolean {
  if (dueAt === null || state !== 'open') return false;

  const trimmed = dueAt.trim();
  const at = Date.parse(trimmed);
  if (Number.isNaN(at)) return false;

  if (!DATE_ONLY.test(trimmed)) return at < now.getTime();

  const day = (ms: number) => {
    const d = new Date(ms);
    return Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate());
  };
  return day(at) < day(now.getTime());
}
