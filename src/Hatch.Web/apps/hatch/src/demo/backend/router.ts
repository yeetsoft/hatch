/* A request path in, a Response out. A route is a method, a pattern such as
   `/api/issues/:key/comments`, and a handler that is given what the pattern
   caught. The first route that matches wins, so a literal such as
   `/api/runners/suggest-name` is listed before any `:name`. */

import type { DemoState } from './state';

export interface RouteContext {
  /** What each `:name` in the pattern caught, decoded. */
  params: Record<string, string>;
  query: URLSearchParams;
  state: DemoState;
  /** The request's JSON body as parsed, or null where there was none or it was not JSON. */
  body: unknown;
}

/** A route's method where it answers every method. */
export const ANY = 'ANY';

export interface Route {
  method: string;
  pattern: string;
  handle(ctx: RouteContext): Response;
}

/** What the demo says to a write, or to a read it has nothing for. */
export const NOT_DONE = 'The demo does not do this.';

const JSON_TYPE = { 'Content-Type': 'application/json' };

/** A JSON answer. Never a 401: the page sends a 401 to sign in, and the demo
    has nobody to sign in as. */
export function json(body: unknown, status = 200): Response {
  if (status === 401) throw new Error('The demo never answers 401.');
  return new Response(JSON.stringify(body), { status, headers: JSON_TYPE });
}

export function noContent(): Response {
  return new Response(null, { status: 204, headers: JSON_TYPE });
}

/** A 403 that says why, in the `{ error }` shape the client reads a sentence from. */
export function refuse(sentence: string): Response {
  return json({ error: sentence }, 403);
}

export function notFound(sentence: string): Response {
  return json({ error: sentence }, 404);
}

/** A 400 that says what was wrong, as the server's own sentence. */
export function badRequest(sentence: string): Response {
  return json({ error: sentence }, 400);
}

/** A 409 for a write that arrived too late to mean what it said. */
export function conflict(sentence: string): Response {
  return json({ error: sentence }, 409);
}

function segments(path: string): string[] {
  return path.split('/').filter((part) => part !== '');
}

/** What `pattern` catches from `path`, or null where it does not fit. */
export function matchPattern(pattern: string, path: string): Record<string, string> | null {
  const want = segments(pattern);
  const have = segments(path);
  if (want.length !== have.length) return null;
  const params: Record<string, string> = {};
  for (let i = 0; i < want.length; i += 1) {
    const part = want[i];
    const seen = have[i];
    if (part.startsWith(':')) {
      try {
        params[part.slice(1)] = decodeURIComponent(seen);
      } catch {
        return null;
      }
    } else if (part !== seen) {
      return null;
    }
  }
  return params;
}

/** The answer for one request: the first route that fits, else a refusal in words. */
export function dispatch(
  routes: Route[],
  method: string,
  path: string,
  query: URLSearchParams,
  state: DemoState,
  body: unknown = null,
): Response {
  for (const route of routes) {
    if (route.method !== method && route.method !== ANY) continue;
    const params = matchPattern(route.pattern, path);
    if (params !== null) return route.handle({ params, query, state, body });
  }
  return refuse(NOT_DONE);
}

/** A route for one method other than GET. */
export function write(method: 'POST' | 'PATCH' | 'PUT' | 'DELETE', pattern: string, handle: (ctx: RouteContext) => Response): Route {
  return { method, pattern, handle };
}

/** A GET route, for the many that are only that. */
export function get(pattern: string, handle: (ctx: RouteContext) => Response): Route {
  return { method: 'GET', pattern, handle };
}

/** A route that answers whatever the method. */
export function any(pattern: string, handle: (ctx: RouteContext) => Response): Route {
  return { method: ANY, pattern, handle };
}
