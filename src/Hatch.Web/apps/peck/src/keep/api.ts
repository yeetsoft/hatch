import type { Failure } from './types';

/** Why a call did not bring an answer back. Never `storage`: that one is the database's. */
export type CallFailure = Exclude<Failure, 'storage'>;

export type CallResult<T> =
  | { kind: 'ok'; body: T }
  /** `304`: the mark sent is still the answer. */
  | { kind: 'unchanged' }
  /** `404`: Hatch has no such thing for this person. */
  | { kind: 'missing' }
  | { kind: 'failed'; reason: CallFailure };

const REVISION = 'Hatch-Revision';

/**
 * The one place Peck's lists call Hatch. A refresh is on a phone that is
 * reading, so nothing here sends the page to sign in: a refusal is a reason for
 * the strip, not a jump.
 *
 * Every answer of Hatch's own carries `Hatch-Revision`, so one without it came
 * from something in between - a plane's Wi-Fi sign-in page - and is no signal.
 */
export function createApi(fetch: typeof globalThis.fetch) {
  async function call<T>(path: string, mark?: string): Promise<CallResult<T>> {
    const headers: Record<string, string> = { Accept: 'application/json' };
    if (mark !== undefined) headers['If-None-Match'] = `"${mark}"`;

    let response: Response;
    try {
      response = await fetch(path, { credentials: 'same-origin', headers });
    } catch {
      return failed('no-signal');
    }

    if (!response.headers.has(REVISION)) return failed('no-signal');
    if (response.status === 304) return { kind: 'unchanged' };
    if (response.status === 401) return failed('signed-out');
    if (response.status === 404) return { kind: 'missing' };
    if (response.status === 403) {
      const body = await readJson<{ error?: unknown }>(response);
      return failed(body.ok && body.value?.error === 'pending_approval' ? 'signed-out' : 'hatch-failing');
    }
    if (!response.ok) return failed('hatch-failing');
    if (response.status === 204) return { kind: 'ok', body: null as T };

    const body = await readJson<T>(response);
    if (body.ok) return { kind: 'ok', body: body.value as T };
    return failed(body.cutOff ? 'no-signal' : 'hatch-failing');
  }

  return { call };
}

export type Api = ReturnType<typeof createApi>;

const failed = (reason: CallFailure): { kind: 'failed'; reason: CallFailure } => ({ kind: 'failed', reason });

/** A body that is not JSON is Hatch failing; one that stopped coming is the signal going. */
async function readJson<T>(response: Response): Promise<{ ok: true; value: T | null } | { ok: false; cutOff: boolean }> {
  try {
    return { ok: true, value: (await response.json()) as T | null };
  } catch (error) {
    return { ok: false, cutOff: !(error instanceof SyntaxError) };
  }
}
