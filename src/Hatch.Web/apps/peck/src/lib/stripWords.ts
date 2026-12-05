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

/** The strip's words. Empty where there is no strip. */
export function stripText(standing: Standing): string {
  switch (standing.kind) {
    case 'clear':
      return '';
    case 'no-signal':
      return standing.saved > 0 ? `No signal · ${standing.saved} saved` : 'No signal';
    case 'sending':
      return `Sending ${standing.sent} of ${standing.of}`;
    case 'needs-you':
      return standing.of > 0 ? `Sent ${standing.sent} of ${standing.of}. ${needs(standing.aside)}` : needs(standing.aside);
  }
}

/** The state in a sentence, with no counts, for a screen reader to say when it changes. */
export function stateSentence(standing: Standing): string {
  switch (standing.kind) {
    case 'clear':
      return '';
    case 'no-signal':
      return 'No signal. Your changes are saved on this phone.';
    case 'sending':
      return 'Sending what you did offline.';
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

