import { formatTime } from './formatTime';
import type { Note } from '../keep/workSession';

const short = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });

/** Notes by time, then id, each id once: a read and a save that both brought the same note leave one. */
export function mergeNotes(held: readonly Note[], more: readonly Note[]): Note[] {
  const byId = new Map<string, Note>();
  for (const note of [...held, ...more]) byId.set(note.id, note);
  return [...byId.values()].sort((a, b) => a.at - b.at || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
}

/** `HH:mm`, with a short date in front where the note was not made today. */
export function noteTimeLabel(at: number, now: Date): string {
  const when = new Date(at);
  const time = formatTime(at);
  return when.toDateString() === now.toDateString() ? time : `${short.format(when)} ${time}`;
}
