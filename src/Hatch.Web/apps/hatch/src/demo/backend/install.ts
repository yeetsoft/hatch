/* The door. `installDemoBackend` takes over `fetch`: a request under `/api/` is
   answered here, from the sample, as a real `Response`; anything else goes to
   the `fetch` that was there before, untouched. It hands back the way to put
   that one back. */

import { dispatch } from './router';
import { routes } from './routes';
import { createDemoState } from './state';

export interface DemoBackendOptions {
  /** The moment the sample is dated from. Defaults to now. */
  now?: Date;
  /** Where a request outside `/api/` goes. Defaults to the `fetch` found. */
  realFetch?: typeof fetch;
}

interface Target {
  method: string;
  path: string;
  query: URLSearchParams;
}

const SCHEME_AND_HOST = /^[a-zA-Z][a-zA-Z0-9+.-]*:\/\/[^/?#]*/;

/** The path and query of a request, by hand: no scheme or host, cut at `?` and `#`. */
function targetOf(input: string | URL | Request, init: RequestInit | undefined): Target {
  const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
  const method = init?.method ?? (typeof input === 'object' && 'method' in input ? input.method : undefined) ?? 'GET';
  const rest = url.replace(SCHEME_AND_HOST, '');
  const withoutHash = rest.split('#')[0];
  const mark = withoutHash.indexOf('?');
  const path = mark < 0 ? withoutHash : withoutHash.slice(0, mark);
  const query = mark < 0 ? '' : withoutHash.slice(mark + 1);
  return { method: method.toUpperCase(), path, query: new URLSearchParams(query) };
}

/** The JSON a request carries, or null where it carries none or it does not parse. */
function bodyOf(init: RequestInit | undefined): unknown {
  if (typeof init?.body !== 'string') return null;
  try {
    const parsed: unknown = JSON.parse(init.body);
    return parsed;
  } catch {
    return null;
  }
}

/** Replaces `globalThis.fetch`. Returns the call that puts it back. */
export function installDemoBackend(options: DemoBackendOptions = {}): () => void {
  const found = globalThis.fetch;
  const realFetch = options.realFetch ?? found;
  const state = createDemoState(options.now ?? new Date());

  globalThis.fetch = (input: string | URL | Request, init?: RequestInit): Promise<Response> => {
    const target = targetOf(input, init);
    if (!target.path.startsWith('/api/')) return realFetch(input, init);
    const signal = init?.signal;
    if (signal?.aborted) return Promise.reject(signal.reason);
    return Promise.resolve(dispatch(routes, target.method, target.path, target.query, state, bodyOf(init)));
  };

  return () => {
    globalThis.fetch = found;
  };
}
