import { atToday, fromLocalInput, latestEnd } from './clockTime';

/** A time the person gave, as the ISO instant to send, or the sentence that says why it will not do. Checked before anything is sent. */
export type Chosen = { ok: true; at: string } | { ok: false; sentence: string };

const BEFORE_START = 'That is before you clocked in.';
const NO_TIME = 'Say a time first.';

/** **Started earlier?**: a time of day, today or yesterday, never ahead of now and never more than 24 hours back. */
export function chooseStart(hhmm: string, now: Date): Chosen {
  const at = atToday(hhmm, now);
  return at ? { ok: true, at: at.toISOString() } : { ok: false, sentence: NO_TIME };
}

/** **It ended earlier**: a time of day between the start and now. */
export function chooseEarlierEnd(hhmm: string, startedAt: string, now: Date): Chosen {
  const at = atToday(hhmm, now);
  if (!at) return { ok: false, sentence: NO_TIME };
  return within(at, startedAt, now);
}

/** **Clock out** on a session that ran past 24 hours: a date and time from the start to the earlier of now and 24 hours on. */
export function chooseLateEnd(local: string, startedAt: string, now: Date): Chosen {
  const at = fromLocalInput(local);
  if (!at) return { ok: false, sentence: NO_TIME };
  return within(at, startedAt, now);
}

function within(at: Date, startedAt: string, now: Date): Chosen {
  const start = Date.parse(startedAt);
  // The input holds whole minutes, and a start has seconds: the minute it began in is the start.
  const chosen = at.getTime() < start && start - at.getTime() < 60_000 ? new Date(start) : at;
  if (chosen.getTime() < start) return { ok: false, sentence: BEFORE_START };
  if (chosen.getTime() > latestEnd(startedAt, now).getTime()) {
    return { ok: false, sentence: 'That is in the future, or more than 24 hours after you clocked in.' };
  }
  return { ok: true, at: chosen.toISOString() };
}
