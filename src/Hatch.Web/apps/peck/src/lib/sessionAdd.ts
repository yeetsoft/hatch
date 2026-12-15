import { fromLocalInput, toHhmm } from './clockTime';

/**
 * What has been typed into the form that adds a session after the fact. The end and the hours work each other out, so
 * only one of them is held as the person's own: `by` says which was typed last, and the other follows it.
 */
export type AddTyped = {
  /** `2026-11-05`, the day the session started. */
  day: string;
  /** `09:30`, or empty. */
  start: string;
  /** `11:00`, or empty. Held as typed only while `by` is `end`. */
  end: string;
  /** `1.5`, or empty. Held as typed only while `by` is `hours`. */
  hours: string;
  by: 'end' | 'hours';
};

/** A new form: the day, and nothing else known yet. */
export const blankAdd = (day: string): AddTyped => ({ day, start: '', end: '', hours: '', by: 'end' });

/** What the form shows and can send for what is typed. */
export type AddView = {
  /** The moment the session started, or null where the day or the start is not known. */
  startAt: Date | null;
  /** The moment it ended, or null where it is not known: the end or the hours is empty, or no time. */
  endAt: Date | null;
  /** What the **End** box holds: as typed, or worked out from the hours. */
  end: string;
  /** What the **Hours** box holds: as typed, or the exact length to two places. */
  hours: string;
  /** Whether there is a start and an end, the end after the start: **Save** is shut otherwise. */
  sendable: boolean;
};

/** The most hours the form works out an end for; Hatch refuses a longer session in its own words. */
const MOST_HOURS = 24;

/** `value` read as a number of hours: `1.5`, `.5` or `1,5`; null where it is none or is not above nothing. */
export function hoursOf(value: string): number | null {
  const text = value.trim();
  if (!/^(\d+([.,]\d*)?|[.,]\d+)$/.test(text)) return null;
  const hours = Number(text.replace(',', '.'));
  return Number.isFinite(hours) && hours > 0 && hours <= MOST_HOURS ? hours : null;
}

/** The moment of `day` at `hhmm` in the phone's own zone, or null where either is not one. */
const momentOn = (day: string, hhmm: string): Date | null => (/^\d{2}:\d{2}$/.test(hhmm) ? fromLocalInput(`${day}T${hhmm}`) : null);

/** The same clock time on the next day, in the phone's own zone, where a day has 23 or 25 hours too. */
function nextDay(at: Date): Date {
  const next = new Date(at);
  next.setDate(next.getDate() + 1);
  return next;
}

/**
 * The first moment at or after `start` whose clock time is `hhmm`: on the start's own day, or the next where that is
 * already behind it. Null where `hhmm` is not a time. This is how an end, and a note's time, are read from a time box.
 */
export function momentAtOrAfter(start: Date, hhmm: string): Date | null {
  if (!/^\d{2}:\d{2}$/.test(hhmm)) return null;
  const [hours, minutes] = hhmm.split(':').map(Number);
  if (hours > 23 || minutes > 59) return null;
  const on = new Date(start);
  on.setHours(hours, minutes, 0, 0);
  if (Number.isNaN(on.getTime())) return null;
  return on.getTime() < start.getTime() ? nextDay(on) : on;
}

/**
 * Reads what is typed. An end is a time on the day, or on the next where it is not after the start, so a session may
 * run past midnight. Hours are the exact length: `1.5` is an end 90 minutes on, and an end shows its length to two
 * places however it is rounded in the person's own step.
 */
export function addOf(typed: AddTyped): AddView {
  const startAt = momentOn(typed.day, typed.start);

  if (typed.by === 'hours') {
    const hours = hoursOf(typed.hours);
    const endAt = startAt !== null && hours !== null ? new Date(startAt.getTime() + Math.round(hours * 60) * 60_000) : null;
    return { startAt, endAt, end: endAt === null ? '' : toHhmm(endAt), hours: typed.hours, sendable: startAt !== null && endAt !== null };
  }

  // An end that is not after the start is the next day's: the start's own time is a full day on, which Hatch allows.
  const found = startAt === null ? null : momentAtOrAfter(startAt, typed.end);
  const endAt = found !== null && startAt !== null && found.getTime() === startAt.getTime() ? nextDay(found) : found;
  const hours = startAt !== null && endAt !== null ? ((endAt.getTime() - startAt.getTime()) / 3_600_000).toFixed(2) : '';
  return { startAt, endAt, end: typed.end, hours, sendable: startAt !== null && endAt !== null };
}

/** The end typed: it wins over the hours until the hours are typed. */
export const typeEnd = (typed: AddTyped, end: string): AddTyped => ({ ...typed, end, by: 'end' });

/** The hours typed: they win over the end until the end is typed. */
export const typeHours = (typed: AddTyped, hours: string): AddTyped => ({ ...typed, hours, by: 'hours' });

/**
 * The day the form opens on: `asked` (`?day=`) where it is a real day that is not after today, else today. `today` is
 * `YYYY-MM-DD` in the phone's own zone.
 */
export function openingDay(asked: string | null, today: string): string {
  if (asked === null || !/^\d{4}-\d{2}-\d{2}$/.test(asked) || asked > today) return today;
  const [year, month, day] = asked.split('-').map(Number);
  const real = new Date(Date.UTC(year, month - 1, day));
  return real.getUTCFullYear() === year && real.getUTCMonth() === month - 1 && real.getUTCDate() === day ? asked : today;
}
