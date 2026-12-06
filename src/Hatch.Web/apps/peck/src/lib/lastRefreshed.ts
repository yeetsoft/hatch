import { formatTime } from './formatTime';

/**
 * When the lists on this phone were last refreshed: the newest time Hatch
 * answered for any of them, as `HH:mm`. `zone` is for a test to fix.
 */
export function lastRefreshed(lists: readonly { answeredAt: number }[], zone?: string): string {
  if (lists.length === 0) return 'Not yet';
  return formatTime(Math.max(...lists.map((list) => list.answeredAt)), zone);
}
