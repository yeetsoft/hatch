import { formatDate } from './formatDate';

const DAY = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

/**
 * A due date as a chip says it: `today`, `tomorrow`, or a day's three-letter
 * name for the rest of the coming week, and the date after that or once it has
 * passed. `dueAt` is a day (`2026-12-11`) read as that day wherever the phone is;
 * anything else is dated as `formatDate` does. `now` is read by its local day.
 */
export function dueWords(dueAt: string, now: Date): string {
  const day = /^(\d{4})-(\d{2})-(\d{2})$/.exec(dueAt.trim());
  if (!day) return formatDate(dueAt);
  const due = new Date(Number(day[1]), Number(day[2]) - 1, Number(day[3]));
  const from = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const ahead = Math.round((due.getTime() - from.getTime()) / 86_400_000);
  if (ahead === 0) return 'today';
  if (ahead === 1) return 'tomorrow';
  if (ahead > 1 && ahead < 7) return DAY[due.getDay()];
  return formatDate(dueAt);
}
