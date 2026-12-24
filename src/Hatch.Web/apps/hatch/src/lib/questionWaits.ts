/* How long a project's questions wait, as the project dialog draws it: a number
   and a unit, where the server holds whole minutes. No DOM. */

export type WaitUnit = 'minutes' | 'hours' | 'days';

/** One wait as typed: the amount stays text, so a blank box reads as never rather than as 0. */
export interface Wait {
  amount: string;
  unit: WaitUnit;
}

export type QuestionLevel = 'build' | 'merge';

export const WAIT_UNITS: readonly WaitUnit[] = ['minutes', 'hours', 'days'];

const MINUTES_IN: Record<WaitUnit, number> = { minutes: 1, hours: 60, days: 1440 };

/** The server's own bounds, less one and plus one: a value past either is sent just outside it, and the server refuses it in its own sentence. */
const LOWEST_SENT = -1;
const HIGHEST_SENT = 43201;

/** A wait as the person will read it back: the largest unit that divides the minutes, so 90 is 90 minutes and 1440 is 1 day. An empty wait takes the unit its box starts at. */
export function waitFromMinutes(minutes: number | null | undefined, emptyUnit: WaitUnit): Wait {
  if (minutes == null) return { amount: '', unit: emptyUnit };
  const unit: WaitUnit = minutes % 1440 === 0 ? 'days' : minutes % 60 === 0 ? 'hours' : 'minutes';
  return { amount: String(minutes / MINUTES_IN[unit]), unit };
}

/** The minutes a wait asks for, or null for a blank box. Text that is no whole number of minutes is sent as 0, which the server refuses, rather than as a null that would quietly mean never. */
export function minutesFromWait(wait: Wait): number | null {
  const trimmed = wait.amount.trim();
  if (trimmed === '') return null;
  const amount = Number(trimmed);
  if (!Number.isFinite(amount)) return 0;
  // 1.1 hours is 66.00000000000001 minutes: round the noise off before asking whether it is whole.
  const minutes = Math.round(amount * MINUTES_IN[wait.unit] * 1e6) / 1e6;
  if (!Number.isInteger(minutes)) return 0;
  return Math.min(HIGHEST_SENT, Math.max(LOWEST_SENT, minutes));
}

function words(minutes: number): string {
  const { amount, unit } = waitFromMinutes(minutes, 'minutes');
  const one = amount === '1';
  return `${amount} ${one ? unit.slice(0, -1) : unit}`;
}

/** What the project's waits come to, said once, for a reader who has no control. */
export function questionWaitsSentence(
  easyMinutes: number | null | undefined,
  hardMinutes: number | null | undefined,
  level: QuestionLevel | null | undefined,
): string {
  const then = level === 'merge' ? 'then the work is built and merged' : 'then the work is built';
  const easy = easyMinutes ?? null;
  const hard = hardMinutes ?? null;
  if (easy !== null && hard !== null) return `An easy question waits ${words(easy)} and a hard one ${words(hard)}, ${then}.`;
  if (easy !== null) return `An easy question waits ${words(easy)}, ${then}. A hard one waits for a person.`;
  if (hard !== null) return `A hard question waits ${words(hard)}, ${then}. An easy one waits for a person.`;
  return 'Questions wait for a person.';
}
