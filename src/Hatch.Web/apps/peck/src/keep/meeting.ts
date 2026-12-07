/**
 * The meeting the phone keeps while a person captures asks in one: one at
 * most, begun on a list and ended by the person. Pure, with time in ms since
 * the epoch; the database is `keep`'s. Shaped like `stretch.ts`.
 */
import { fold } from '../lib/findPeople';

/** Somebody who may be asking: the name as shown, and the login behind it where the name is a member's. */
export type Person = { name: string; personId?: string };

/**
 * One line captured. `id` is the id of the `make` that made the todo, which `resolveTodo` finds the todo by before and after its key arrives.
 * An `again` note is a line counted as asked again on a todo already there, so it made none: `id` is then the id of the comment's change,
 * and `again.todo` the key (or the id of the `make`) of the todo counted. Notes kept before this have no `again`.
 */
export type Note = { id: string; at: number; title: string; again?: { todo: string } };

/**
 * The one running meeting. `asking` is the name of the person chosen as asking
 * (one of `people`), or null for nobody. `notes` are the lines in the order made.
 */
export type Meeting = { list: string; name: string; startedAt: number; people: Person[]; asking: string | null; notes: Note[] };

/** The longest name a meeting is given. */
export const NAME_MOST = 200;

export const begin = (list: string, name: string, at: number): Meeting => ({ list, name: name.trim(), startedAt: at, people: [], asking: null, notes: [] });

/**
 * Adds a person and makes them the one asking. A name already there (ignoring
 * case and accents) is not added twice: that person is chosen, and takes the
 * login the new one carries where the earlier one had none.
 */
export function addPerson(meeting: Meeting, person: Person): Meeting {
  const name = person.name.trim();
  if (name === '') return meeting;
  const same = meeting.people.find((one) => fold(one.name) === fold(name));
  if (same) {
    const people = meeting.people.map((one) => (one === same && one.personId === undefined && person.personId ? { ...one, personId: person.personId } : one));
    return { ...meeting, people, asking: same.name };
  }
  return { ...meeting, people: [...meeting.people, { name, ...(person.personId ? { personId: person.personId } : {}) }], asking: name };
}

/** Taps a chip: that person asks, or, where they already do, nobody does. A name not among the people changes nothing. */
export function toggleAsking(meeting: Meeting, name: string): Meeting {
  if (!meeting.people.some((one) => one.name === name)) return meeting;
  return { ...meeting, asking: meeting.asking === name ? null : name };
}

/** The person chosen as asking, with their login where they have one. */
export const asker = (meeting: Meeting): Person | undefined => meeting.people.find((one) => one.name === meeting.asking);

export const addNote = (meeting: Meeting, note: Note): Meeting => ({ ...meeting, notes: [...meeting.notes, note] });

/** Whole minutes since the meeting began; never negative. */
export const minutesIn = (meeting: Meeting, now: number): number => Math.max(0, Math.floor((now - meeting.startedAt) / 60_000));

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** The name offered for a meeting on a list: its name and the day, as `Fernhill 6 Dec`, in the phone's own zone. */
export const suggestedName = (listName: string, now: Date): string => `${listName} ${now.getDate()} ${MONTHS[now.getMonth()]}`;
