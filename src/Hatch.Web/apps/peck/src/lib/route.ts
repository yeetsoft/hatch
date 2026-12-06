/** Where a path under `/peck/` goes. */
export type Route = { kind: 'list'; key: string } | { kind: 'home' };

const LIST = /^\/peck\/lists\/([^/]+)\/?$/;

/**
 * `pathname` to a route. `/peck/lists/{key}` (a trailing slash is fine) is that
 * list, its key decoded; anything else, including a path deeper than a list -
 * HA-3027 and HA-3028 add their own - is home.
 */
export function routeOf(pathname: string): Route {
  const match = LIST.exec(pathname);
  if (!match) return { kind: 'home' };

  let key: string;
  try {
    key = decodeURIComponent(match[1]);
  } catch {
    key = match[1];
  }

  return key === '' ? { kind: 'home' } : { kind: 'list', key };
}
