import type { HeardName, ListMember, ShownTodo } from '../keep/types';
import { fold, MOST_FOUND } from './findPeople';
import type { Mark } from './markWord';

const timeOf = (at: string | null): number => {
  if (at === null) return Number.NEGATIVE_INFINITY;
  const time = Date.parse(at);
  return Number.isNaN(time) ? 0 : time;
};

const later = (a: string | null, b: string | null): string | null => (timeOf(b) > timeOf(a) ? b : a);

/**
 * The names a list has heard from, for the capture bar to offer, most recent first.
 *
 * It starts from the answer Hatch last gave (`kept`) and lays the todos over it,
 * so a name typed on this phone is offered before the queue has sent it: a name
 * the answer lacks is added from the todos that carry it, and one it holds is
 * moved only by a todo made here and not yet sent, which the answer cannot have
 * counted. Members who never asked follow, A to Z. After `>` or `→` only
 * members are offered, since only a member can do a todo.
 */
export function heardNames(kept: readonly HeardName[] | undefined, todos: readonly ShownTodo[], members: readonly ListMember[], mark: Mark): HeardName[] {
  const entries = new Map<string, HeardName>((kept ?? []).map((one) => [one.name, { ...one }]));

  // The names Hatch has not heard yet: gathered from every todo that carries one, each todo once.
  const fresh = new Map<string, HeardName & { idAt: number }>();
  for (const todo of todos) {
    const name = todo.askedBy?.name.trim();
    if (!name) continue;
    const have = entries.get(name);
    if (have) {
      // Only a todo Hatch has not seen can add to what it said.
      if (todo.madeHere) {
        have.count += 1;
        have.lastHeardAt = later(have.lastHeardAt, todo.createdAt);
      }
      continue;
    }
    const was = fresh.get(name) ?? { name, personId: null, lastHeardAt: null, count: 0, idAt: Number.NEGATIVE_INFINITY };
    was.count += 1;
    was.lastHeardAt = later(was.lastHeardAt, todo.createdAt);
    const id = todo.askedBy?.personId;
    if (id && timeOf(todo.createdAt) >= was.idAt) {
      was.personId = id;
      was.idAt = timeOf(todo.createdAt);
    }
    fresh.set(name, was);
  }
  for (const one of fresh.values()) {
    entries.set(one.name, { name: one.name, personId: one.personId, lastHeardAt: one.lastHeardAt, count: one.count });
  }

  // Members who never asked, by name ignoring case or by person id, as Hatch compares.
  const listedNames = new Set([...entries.keys()].map((name) => name.toLowerCase()));
  const listedIds = new Set([...entries.values()].map((one) => one.personId).filter((id): id is string => id !== null));
  for (const member of members) {
    if (listedIds.has(member.personId) || listedNames.has(member.name.toLowerCase())) continue;
    entries.set(member.name, { name: member.name, personId: member.personId, lastHeardAt: null, count: 0 });
  }

  const all = [...entries.values()].sort((a, b) => timeOf(b.lastHeardAt) - timeOf(a.lastHeardAt) || a.name.localeCompare(b.name));
  if (mark === '@') return all;

  const memberIds = new Set(members.map((member) => member.personId));
  const memberNames = new Set(members.map((member) => member.name.toLowerCase()));
  return all.filter((one) => (one.personId !== null && memberIds.has(one.personId)) || memberNames.has(one.name.toLowerCase()));
}

/** The names that begin with what was typed, accents and capitals aside, in the order given and no more than `MOST_FOUND`. Nothing typed offers the first few. */
export function namesStartingWith(names: readonly HeardName[], typed: string): string[] {
  const wanted = fold(typed);
  return names
    .filter((one) => fold(one.name).startsWith(wanted))
    .slice(0, MOST_FOUND)
    .map((one) => one.name);
}

/**
 * The names a meeting is among, put first among the names the capture bar offers
 * for `@`: the people at the meeting are who is likely to be named. A person
 * the list has already heard keeps the entry it has, in its place among them;
 * one it has not is added as a name never heard, with the login they were added with.
 */
export function withMeetingPeople(names: readonly HeardName[], people: readonly { name: string; personId?: string }[]): HeardName[] {
  const have = (name: string) => names.find((one) => fold(one.name) === fold(name));
  const here = people.map((person) => have(person.name) ?? { name: person.name, personId: person.personId ?? null, lastHeardAt: null, count: 0 });
  const taken = new Set(here.map((one) => fold(one.name)));
  return [...here, ...names.filter((one) => !taken.has(fold(one.name)))];
}
