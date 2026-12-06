const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const WEEK = 7 * DAY;

/**
 * How long ago `createdAt` was, as one unit in words: `now` under a minute,
 * then minutes, hours, days and weeks. A time after `now` reads `now` too,
 * rather than a negative span. Never the board's own `formatSpan`: Peck's
 * ages are this one unit, not that one's longer sentence.
 */
export function ageWords(createdAt: string, now: Date): string {
  const elapsed = Math.max(0, now.getTime() - Date.parse(createdAt));

  if (elapsed < MINUTE) return 'now';
  if (elapsed < HOUR) return `${Math.floor(elapsed / MINUTE)}m`;
  if (elapsed < DAY) return `${Math.floor(elapsed / HOUR)}h`;
  if (elapsed < WEEK) return `${Math.floor(elapsed / DAY)}d`;
  return `${Math.floor(elapsed / WEEK)}w`;
}
