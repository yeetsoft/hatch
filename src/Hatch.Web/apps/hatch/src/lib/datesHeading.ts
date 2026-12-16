import { momentTitle, parseMoment } from './schedule';

/**
 * What the New issue dialog's folded Dates heading says about the dates inside
 * it: each date that is set, named with its day, so a dialog never files a date
 * nobody can see. `momentTitle` already names the weekday ("Tuesday, 15
 * December 2026"), so the day is named without more work here.
 *
 * A string that does not parse is skipped, as the field itself reads it back
 * as nothing. Null when neither date is set.
 */
export function datesHeading(readyAt: string | null | undefined, dueAt: string | null | undefined): string | null {
  const parts: string[] = [];

  const ready = parseMoment(readyAt);
  if (ready) parts.push(`Ready to start ${momentTitle(ready)}`);

  const due = parseMoment(dueAt);
  if (due) parts.push(`Due ${momentTitle(due)}`);

  return parts.length > 0 ? parts.join(' · ') : null;
}
