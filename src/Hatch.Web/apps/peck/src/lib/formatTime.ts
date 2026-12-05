/**
 * A moment as `HH:mm`, 24-hour, in the phone's own zone. `zone` is for a test
 * to fix; left out, it is the zone the phone is in.
 */
export function formatTime(at: number, zone?: string): string {
  return new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: zone }).format(at);
}
