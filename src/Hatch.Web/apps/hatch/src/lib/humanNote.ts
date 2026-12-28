import type { HumanNote } from '../types';

/** Mirror HumanNoteDto in src/Hatch.Contracts/Dtos.cs. */
export const HUMAN_NOTE_MAX_DO = 300;
export const HUMAN_NOTE_MAX_WITH = 60;
export const HUMAN_NOTE_MIN_MINUTES = 1;
export const HUMAN_NOTE_MAX_MINUTES = 480;

/** Trimmed, with newlines and runs of space made one space - the server's own rule, so a press that changes nothing is not sent. */
export function oneLine(text: string): string {
  return text.replace(/\s+/g, ' ').trim();
}

/** What a minutes box reads for the saved number: blank for none. */
export function minutesDraft(minutes: number | null | undefined): string {
  return minutes == null ? '' : String(minutes);
}

/** The minutes a box holds: null for blank, NaN for what is not a number. */
export function minutesOf(draft: string): number | null {
  const text = draft.trim();
  return text === '' ? null : Number(text);
}

/** The note to send for one part changed, the other two kept as the ticket holds them. */
export function withPart(note: HumanNote | null | undefined, part: Partial<HumanNote>): HumanNote {
  return { do: note?.do ?? null, minutes: note?.minutes ?? null, with: note?.with ?? null, ...part };
}

/** Whether the ticket has a sentence for what to do. */
export function hasSentence(note: HumanNote | null | undefined): boolean {
  return (note?.do ?? '') !== '';
}
