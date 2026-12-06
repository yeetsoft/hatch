/** Where a path under `/peck/` goes. */
export type Route = { kind: 'list'; key: string } | { kind: 'todo'; list: string; ref: string } | { kind: 'sort'; key: string } | { kind: 'home' };

const LIST = /^\/peck\/lists\/([^/]+)\/?$/;
const TODO = /^\/peck\/lists\/([^/]+)\/todos\/([^/]+)\/?$/;
const SORT = /^\/peck\/lists\/([^/]+)\/sort\/?$/;

function decoded(part: string): string {
  try {
    return decodeURIComponent(part);
  } catch {
    return part;
  }
}

/**
 * `pathname` to a route. `/peck/lists/{key}` (a trailing slash is fine) is
 * that list, `/peck/lists/{key}/todos/{ref}` is one of its todos, and
 * `/peck/lists/{key}/sort` is Sort, each key or ref decoded; `ref` is a
 * todo's own key, or, for one made on this phone and not yet sent, the id of
 * the `make` that made it (`lib/todoRef.ts#resolveTodo`). Anything else is home.
 */
export function routeOf(pathname: string): Route {
  const todo = TODO.exec(pathname);
  if (todo) {
    const list = decoded(todo[1]);
    const ref = decoded(todo[2]);
    return list === '' || ref === '' ? { kind: 'home' } : { kind: 'todo', list, ref };
  }

  const sort = SORT.exec(pathname);
  if (sort) {
    const key = decoded(sort[1]);
    return key === '' ? { kind: 'home' } : { kind: 'sort', key };
  }

  const match = LIST.exec(pathname);
  if (!match) return { kind: 'home' };

  const key = decoded(match[1]);
  return key === '' ? { kind: 'home' } : { kind: 'list', key };
}

/** The address of one todo of one list, both encoded. */
export function todoPath(list: string, ref: string): string {
  return `/peck/lists/${encodeURIComponent(list)}/todos/${encodeURIComponent(ref)}`;
}

/** The address of one list, encoded. */
export function listPath(key: string): string {
  return `/peck/lists/${encodeURIComponent(key)}`;
}

/** The address of a list's Sort, encoded. */
export function sortPath(key: string): string {
  return `/peck/lists/${encodeURIComponent(key)}/sort`;
}
