import { formatTime } from './formatTime';
import type { TimeNote, TodoLine } from '../keep/timeMonth';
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

/** One entry of a session's list: a note, or a line for a todo made or finished. */
export type Entry = { type: 'note'; note: TimeNote } | { type: 'line'; line: TodoLine };

/** Notes and todo lines in one list, by time, then id. */
export function entriesByTime(notes: readonly TimeNote[], lines: readonly TodoLine[]): Entry[] {
  const entries: Entry[] = [...notes.map((note): Entry => ({ type: 'note', note })), ...lines.map((line): Entry => ({ type: 'line', line }))];
  const at = (entry: Entry) => (entry.type === 'note' ? entry.note : entry.line);
  return entries.sort((a, b) => at(a).at - at(b).at || (at(a).id < at(b).id ? -1 : at(a).id > at(b).id ? 1 : 0));
}

/** What **Delete session** asks, counting what goes with the session: its notes, and its todo lines. The todos themselves stay. */
export function deleteSessionQuestion(notes: readonly unknown[], lines: readonly unknown[]): string {
  const part = (count: number, one: string, many: string) => `${count} ${count === 1 ? one : many}`;
  if (notes.length === 0 && lines.length === 0) return 'Delete this session?';
  if (lines.length === 0) return `Delete this session and its ${part(notes.length, 'note', 'notes')}?`;
  if (notes.length === 0) return `Delete this session and its ${part(lines.length, 'todo line', 'todo lines')}?`;
  return `Delete this session and its ${part(notes.length, 'note', 'notes')} and ${part(lines.length, 'todo line', 'todo lines')}?`;
}
