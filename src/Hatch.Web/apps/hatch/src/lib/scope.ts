/* The scope - which projects the whole app is looking at - as a vocabulary
   apart from React and the router, the way lib/timeline.ts is apart from the
   timeline page: this app has no DOM test setup, so what can be wrong lives
   in a function with a test beside it. Nothing here touches React or the DOM.

   The URL is the truth: `?scope=AER,FIL`, the keys in the project list's own
   order, and no param at all for every project - naming all is naming none.
   `parseScope` reads it against the project list; `rawScope` reads it against
   nothing, for the moments before the list has loaded.

   `keepScope` is the keeper's whole rule, pure: given where the person just
   arrived and what has been carried so far, it says what to carry on and
   whether the location needs a `scope` put back on it. A click on a link that
   names no scope is a PUSH to a bare path, and the rule answers with the
   REPLACE that puts the scope on it, so each click is still one history
   entry. A POP - a document load, Back, Forward - is never re-applied: the
   address alone says what the scope is, and re-applying it on Back would trap
   the person on an entry they cannot leave. */

import type { NavigationType } from 'react-router-dom';

/** The URL name the scope is held under. */
export const SCOPE = 'scope';

/** The `location.state` flag that makes clearing the scope atomic with the
    location it clears on, so a clear can never be re-applied. */
export const SCOPE_CLEARED = 'hatchScopeCleared';

/** The `location.state` flag a page other than the board sets when it sends
    the person to the board to have the work queue open. One-shot: the board
    clears it on arrival, so Back, a reload and a shared link do not reopen it.
    Read with `=== true`, as SCOPE_CLEARED is. */
export const OPEN_QUEUE = 'hatchOpenQueue';

/** `state` with the OPEN_QUEUE flag removed and everything else - SCOPE_CLEARED
    included - kept. */
export function withoutOpenQueue(state: unknown): Record<string, unknown> {
  const { [OPEN_QUEUE]: _opened, ...rest } = (state ?? {}) as Record<string, unknown>;
  return rest;
}

/** The same flag for the merge trains dialog: set by a page other than the board that sends the person to the
    board to have it open, and cleared by the board on arrival. Read with `=== true`. */
export const OPEN_TRAINS = 'hatchOpenTrains';

/** The merge trains dialog to open at one project's line: set by the attention panel's row for a stalled train,
    whose value is that project's key. Cleared by the board on arrival with OPEN_TRAINS. */
export const OPEN_TRAINS_AT = 'hatchOpenTrainsAt';

/** `state` with the OPEN_TRAINS and OPEN_TRAINS_AT flags removed and everything else kept. */
export function withoutOpenTrains(state: unknown): Record<string, unknown> {
  const { [OPEN_TRAINS]: _opened, [OPEN_TRAINS_AT]: _at, ...rest } = (state ?? {}) as Record<string, unknown>;
  return rest;
}

/** The `scope` value split on `,`, trimmed, empties and duplicates dropped, in
    the order written. No project list is consulted: an unknown key stays. */
export function rawScope(params: URLSearchParams): string[] {
  const keys = (params.get(SCOPE) ?? '')
    .split(',')
    .map((key) => key.trim())
    .filter(Boolean);

  return [...new Set(keys)];
}

/** `raw` filtered to the keys in `projects`, in the project list's own order.
    `[]` - every project - for a single-project list, for a list where every
    key is named, and when nothing is: unknown keys drop silently, and a list
    naming only projects this Hatch does not have is "every project" rather
    than an empty page. */
export function knownKeys(raw: string[], projects: { key: string }[]): string[] {
  if (projects.length < 2) return [];

  const named = new Set(raw);
  const keys = projects.map((project) => project.key).filter((key) => named.has(key));

  return keys.length === projects.length ? [] : keys;
}

/** The ids of the `projects` whose key is in `keys`, in the project list's own
    order. `[]` when `keys` is empty - every project, as `knownKeys` says. */
export function scopeProjectIds(keys: string[], projects: { id: number; key: string }[]): number[] {
  if (keys.length === 0) return [];

  const named = new Set(keys);

  return projects.filter((project) => named.has(project.key)).map((project) => project.id);
}

/** `keys` with `projectKey` appended, for widening the scope by one project.
    Raw: `setScope` runs `withScope`, which puts the keys in the project list's
    order and drops a duplicate or a scope that names every project. */
export function scopeWithProject(keys: string[], projectKey: string): string[] {
  return [...keys, projectKey];
}

/** The keys `rawScope` names that are in `projects`, in the project list's own
    order. See `knownKeys` for the rule. */
export function parseScope(params: URLSearchParams, projects: { key: string }[]): string[] {
  return knownKeys(rawScope(params), projects);
}

/** `cards` whose `projectKey` is in `keys`, order kept - or `cards` itself
    when `keys` is empty, since `[]` is every project, as `knownKeys` says. */
export function cardsInScope<T extends { projectKey: string }>(cards: T[], keys: string[]): T[] {
  if (keys.length === 0) return cards;

  const scoped = new Set(keys);
  return cards.filter((card) => scoped.has(card.projectKey));
}

/** `projects` whose key is in `keys`, order kept - or `projects` itself when
    `keys` is empty, since `[]` is every project, as `knownKeys` says. */
export function projectsInScope<T extends { key: string }>(projects: T[], keys: string[]): T[] {
  if (keys.length === 0) return projects;

  const scoped = new Set(keys);
  return projects.filter((project) => scoped.has(project.key));
}

/** A copy of `params` with `scope` set to `keys` in `allKeys` order joined by
    `,` - or removed when `keys` is empty or holds every key in `allKeys`. Every
    other param is kept; the input is never mutated. */
export function withScope(params: URLSearchParams, keys: string[], allKeys: string[]): URLSearchParams {
  const next = new URLSearchParams(params);
  const chosen = allKeys.filter((key) => keys.includes(key));

  if (chosen.length === 0 || chosen.length === allKeys.length) next.delete(SCOPE);
  else next.set(SCOPE, chosen.join(','));

  return next;
}

/** `''`, or `?` and the params with the commas of the `scope` list written as
    commas: `URLSearchParams` encodes them, and the address must read
    `?scope=AER,FIL`. Parsing accepts either form. */
export function scopeSearch(params: URLSearchParams): string {
  const search = params.toString().replaceAll('%2C', ',');

  return search ? `?${search}` : '';
}

/** `path` with `?scope=K1,K2` appended when `keys` is non-empty, else `path`
    unchanged. For the hrefs that live outside the router; the path has no
    query of its own. */
export function scopedPath(path: string, keys: string[]): string {
  return keys.length > 0 ? `${path}${scopeSearch(new URLSearchParams({ [SCOPE]: keys.join(',') }))}` : path;
}

/** The document title: the scoped keys, comma-joined, and ` - Hatch`, or
    just `Hatch` for no scope. */
export function scopeTitle(keys: string[]): string {
  return keys.length > 0 ? `${keys.join(', ')} - Hatch` : 'Hatch';
}

/** An issue page's document title: `Hatch - ` and the key, then the title once
    the issue is loaded. The key alone stands for an issue still loading or not
    found, where only the address's key is known. */
export function issueTitle(key: string, title?: string | null): string {
  return title ? `Hatch - ${key} ${title}` : `Hatch - ${key}`;
}

export interface KeepScopeInput {
  location: { pathname: string; search: string; hash: string; state: unknown };
  /** react-router's enum, or the strings it holds. */
  navigationType: `${NavigationType}`;
  /** Raw keys: the list may not have loaded when the first click happens, and
      a carry validated against an empty list would drop the scope. */
  carried: string[];
}

export interface KeepScopeResult {
  carried: string[];
  redirect: { pathname: string; search: string; hash: string } | null;
}

/** What to carry on from `location`, and the location to replace it with when
    the scope has to be put back on it. In order:

    1. The URL names a `scope` (even an empty one): that is the scope.
    2. The location's state says the scope was just cleared: nothing carried.
    3. A POP: nothing carried - the address alone is the truth.
    4. Nothing carried: nothing to do.
    5. Otherwise carry on, and redirect to the same path and hash with `scope`
       set to what is carried, every other param untouched and in its order. */
export function keepScope({ location, navigationType, carried }: KeepScopeInput): KeepScopeResult {
  const params = new URLSearchParams(location.search);

  if (params.has(SCOPE)) return { carried: rawScope(params), redirect: null };

  const state = location.state as Record<string, unknown> | null | undefined;
  if (state?.[SCOPE_CLEARED] === true) return { carried: [], redirect: null };

  if (navigationType === 'POP') return { carried: [], redirect: null };

  if (carried.length === 0) return { carried, redirect: null };

  params.set(SCOPE, carried.join(','));

  return {
    carried,
    redirect: { pathname: location.pathname, search: scopeSearch(params), hash: location.hash },
  };
}
