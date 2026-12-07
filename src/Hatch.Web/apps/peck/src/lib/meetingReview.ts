import type { ChangeInput, ShownList, ShownTodo } from '../keep';
import { minutesIn, type Meeting, type Note } from '../keep/meeting';
import { dropChanges } from './tick';
import { resolveTodo } from './todoRef';

/** What the review does with one todo the meeting made. Not choosing is keeping. */
export type Choice = { kind: 'keep' } | { kind: 'drop' } | { kind: 'give'; personId: string; name: string };

/** The choice a row has until the person makes another. */
export const KEEP: Choice = { kind: 'keep' };

/**
 * One todo the meeting made, as the review lists it. `todo` is the todo as the phone shows it, or undefined where
 * the phone no longer holds it. `open` is whether the review may change it: a todo someone else closed meanwhile,
 * or one the phone cannot find, is listed with no choices.
 */
export type ReviewRow = { note: Note; todo: ShownTodo | undefined; title: string; open: boolean };

/** A line counted as asked again: what was typed, and the title of the todo it was counted against. */
export type RepeatRow = { note: Note; title: string; against: string };

type Full = ShownList['full'];

/** One row per todo the meeting made, in the order they were captured. */
export function reviewRows(meeting: Meeting, list: ShownList | undefined): ReviewRow[] {
  return meeting.notes
    .filter((note) => !note.again)
    .map((note) => {
      const todo = list ? resolveTodo(list, note.id) : undefined;
      return { note, todo, title: todo?.title ?? note.title, open: todo?.state === 'open' };
    });
}

/** One row per line counted as asked again, in the order they were captured. */
export function repeatRows(meeting: Meeting, list: ShownList | undefined): RepeatRow[] {
  return meeting.notes
    .filter((note) => note.again)
    .map((note) => {
      const against = note.again && list ? resolveTodo(list, note.again.todo)?.title : undefined;
      return { note, title: note.title, against: against ?? note.title };
    });
}

/**
 * The changes a choice is for the todo `key`, to be made in order. Keep leaves it where the capture put it: none.
 * Drop closes it the way a drop does everywhere (`dropChanges`). Give sets who does it, the write `>name` makes.
 */
export function choiceChanges(full: Full, key: string, choice: Choice): ChangeInput[] {
  switch (choice.kind) {
    case 'keep':
      return [];
    case 'drop': {
      const drop = dropChanges(full, key);
      return drop ? [drop.done] : [];
    }
    case 'give':
      return [{ kind: 'assign', todo: key, assignee: { kind: 'person', id: choice.personId } }];
  }
}

/** The numbers under the review's name. */
export type Counts = { minutes: number; todos: number; again: number };

export const countsOf = (meeting: Meeting, now: number): Counts => {
  const again = meeting.notes.filter((note) => note.again).length;
  return { minutes: minutesIn(meeting, now), todos: meeting.notes.length - again, again };
};

/** "12 min · 3 todos · 1 asked again". */
export function countsWords({ minutes, todos, again }: Counts): string {
  return `${minutes} min · ${todos} ${todos === 1 ? 'todo' : 'todos'} · ${again} asked again`;
}

/** One todo's choice, worked out into the changes it makes, ready to write. */
export type Writing = { key: string; changes: ChangeInput[] };

/**
 * Writes every choice and then ends the meeting, answering whether it did. Each todo is written in order, every
 * change of it before the next todo's; `written` holds the todos done already, so a retry after a failure does not
 * queue the same drop twice. A write that throws stops everything: the meeting is not ended, and false comes back.
 * `change` is `keep.change` and `end` is `keep.endMeeting`, each stamping the moment it is called, so what is
 * queued carries when it was written and a review done offline lands on its own day.
 */
export async function finishReview(writings: readonly Writing[], written: Set<string>, change: (change: ChangeInput) => Promise<unknown>, end: () => Promise<void>): Promise<boolean> {
  try {
    for (const { key, changes } of writings) {
      if (written.has(key)) continue;
      for (const one of changes) await change(one);
      written.add(key);
    }
    await end();
    return true;
  } catch {
    return false;
  }
}
