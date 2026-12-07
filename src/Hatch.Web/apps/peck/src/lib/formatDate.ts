/**
 * A day as `5 Dec 2026`. `iso` is what Hatch sends for a due date: a date, or a
 * date and a time. A date alone is that day wherever the phone is, so it is read
 * as one; a date and time is shown in the phone's own zone. `zone` is for a test
 * to fix. Text that is not a date comes back as it was.
 */
export function formatDate(iso: string, zone?: string): string {
  const at = Date.parse(iso);
  if (Number.isNaN(at)) return iso;
  const dayOnly = /^\d{4}-\d{2}-\d{2}$/.test(iso.trim());
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: dayOnly ? 'UTC' : zone }).format(at);
}
