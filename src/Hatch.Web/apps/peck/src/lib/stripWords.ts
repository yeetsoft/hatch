import type { Standing } from './standing';

/** What a sheet says beyond the standing, read when it opens. */
export type StripDetail = {
  /** The changes still waiting, in the order made, one line each. */
  queue: string[];
  /** The changes held for the person, one line each with why. */
  aside: string[];
  /** The key of each ticket filed by this run. */
  filed: string[];
  /** When the phone's copy of Hatch is from, as `HH:mm`; null before there is one. */
  copyTime: string | null;
};

export const NO_DETAIL: StripDetail = { queue: [], aside: [], filed: [], copyTime: null };

const needs = (count: number) => (count === 1 ? 'One needs you.' : `${count} need you.`);

/** The strip's two halves: what it says, and the count that sits at its right. */
export type StripWords = { message: string; count: string | null };

export function stripWords(standing: Standing): StripWords {
  switch (standing.kind) {
    case 'clear':
      return { message: '', count: null };
    case 'no-signal':
      return { message: 'No signal. Everything still works.', count: standing.saved > 0 ? `${standing.saved} saved` : null };
    case 'sending':
      return { message: 'Back online. Sending.', count: `${standing.sent} of ${standing.of}` };
    case 'needs-you':
      return standing.of > 0
        ? { message: `Sent ${standing.sent} of ${standing.of}. ${needs(standing.aside)}`, count: `${standing.sent} of ${standing.of}` }
        : { message: needs(standing.aside), count: null };
  }
}

/** The strip's words as one line. Empty where there is no strip. */
export function stripText(standing: Standing): string {
  const { message, count } = stripWords(standing);
  return count === null ? message : `${message} ${count}`;
}

/** The state in a sentence, with no counts, for a screen reader to say when it changes. */
export function stateSentence(standing: Standing): string {
  switch (standing.kind) {
    case 'clear':
      return '';
    case 'no-signal':
      return 'No signal. Everything still works.';
    case 'sending':
      return 'Back online. Sending.';
    case 'needs-you':
      return 'Something needs you.';
  }
}

export function sheetTitle(standing: Standing): string {
  switch (standing.kind) {
    case 'no-signal':
      return 'Waits for signal';
    case 'sending':
      return 'Sending what you did offline';
    default:
      return 'Needs you';
  }
}

