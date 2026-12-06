import type { TodoFull } from '../keep/types';

/** What `askersOf` reads of a list: the names Hatch has heard from, and every todo they might have asked. */
type Heard = { askedByNames: readonly string[]; open: readonly Pick<TodoFull, 'askedBy' | 'createdAt'>[]; closed: readonly Pick<TodoFull, 'askedBy' | 'createdAt'>[] };

/**
 * The names this list has heard from, for the Asked by sheet: each name with the
 * newest `createdAt` of a todo, open or closed, that it asked, newest first. A
 * name no todo in the copy carries follows, alphabetical, as Hatch sends them.
 * A name typed on this phone and not yet sent is in the todos and so is here.
 */
export function askersOf(list: Heard): string[] {
  const newest = new Map<string, number>();
  for (const todo of [...list.open, ...list.closed]) {
    const name = todo.askedBy?.name.trim();
    if (!name) continue;
    const at = Date.parse(todo.createdAt);
    newest.set(name, Math.max(newest.get(name) ?? Number.NEGATIVE_INFINITY, Number.isNaN(at) ? 0 : at));
  }

  const names = new Set([...list.askedByNames.map((name) => name.trim()).filter((name) => name !== ''), ...newest.keys()]);
  const byName = (a: string, b: string) => a.localeCompare(b);
  const asked = [...names].filter((name) => newest.has(name)).sort((a, b) => newest.get(b)! - newest.get(a)! || byName(a, b));
  const unasked = [...names].filter((name) => !newest.has(name)).sort(byName);
  return [...asked, ...unasked];
}
