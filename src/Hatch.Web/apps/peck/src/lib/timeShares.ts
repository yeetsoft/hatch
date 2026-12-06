import type { TodoFull } from '../keep/types';

export type TimeShare = { personId: string; label: string; seconds: number };

/** What a person is called where Hatch no longer knows them. */
export const GONE = 'Someone who has left';

/**
 * The time counted on a todo, in all and for each person, in the order Hatch
 * sent. A copy kept before Hatch sent any, or a todo made on this phone, has
 * none, and reads as none. A person with no seconds is left out.
 */
export function timeOf(
  todo: Pick<TodoFull, 'countedSeconds' | 'countedByPerson'>,
  ownerName?: string,
): { total: number; people: TimeShare[] } {
  const people = (todo.countedByPerson ?? [])
    .filter((person) => person.countedSeconds > 0)
    .map((person) => ({
      personId: person.personId,
      label: person.name === null ? GONE : person.name === ownerName ? 'You' : person.name,
      seconds: person.countedSeconds,
    }));
  return { total: todo.countedSeconds ?? 0, people };
}
