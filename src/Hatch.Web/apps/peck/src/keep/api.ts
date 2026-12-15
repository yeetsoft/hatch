import type { Failure, Owner } from './types';

/** Why a call did not bring an answer back. Never `storage`: that one is the database's. */
export type CallFailure = Exclude<Failure, 'storage'>;

export type CallResult<T> =
  | { kind: 'ok'; body: T }
  /** `304`: the mark sent is still the answer. */
  | { kind: 'unchanged' }
  /** `404`: Hatch has no such thing for this person. */
  | { kind: 'missing' }
  | { kind: 'failed'; reason: CallFailure };

export type PostResult<T> =
  | { kind: 'ok'; body: T }
  /** `401`, or a `403` the person waiting for approval reads the same way. */
  | { kind: 'unauthorized' }
  /** `400`: the sentence Hatch gave, or `Hatch could not read this change` where it gave none. */
  | { kind: 'unreadable'; sentence: string }
  /** No answer, a `5xx`, no `Hatch-Revision`, another status, or a body that cannot be read. */
  | { kind: 'failed' };

export type SendResult<T> =
  | { kind: 'ok'; body: T }
  /** `400`, `403` or `409`: Hatch said no, in a sentence of its own. */
  | { kind: 'refused'; status: number; sentence: string }
  /** `401`, or a `403` the person waiting for approval reads the same way. */
  | { kind: 'unauthorized' }
  /** No answer, or one without `Hatch-Revision`: a Wi-Fi sign-in page in the way. */
  | { kind: 'no-signal' }
  /** Hatch answered, with a `5xx`, a `404`, another status, or a body that cannot be read. */
  | { kind: 'failed' };

export type FileResult =
  /** `fileName` is the server's own `Content-Disposition`, or null where it gave none. */
  | { kind: 'ok'; blob: Blob; fileName: string | null }
  /** `401`, or a `403` the person waiting for approval reads the same way. */
  | { kind: 'unauthorized' }
  /** `400`, `404` or `503`: Hatch said no, in a sentence of its own. */
  | { kind: 'refused'; sentence: string }
  /** No answer, or one without `Hatch-Revision`: a Wi-Fi sign-in page in the way. */
  | { kind: 'no-signal' }
  /** Hatch answered, with a `5xx`, another status, or a body that cannot be read. */
  | { kind: 'failed' };

/** What a `400` is answered with where Hatch gives no sentence of its own. */
export const NO_SENTENCE = 'Hatch could not read this change';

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

  async function post<T>(path: string, body: unknown): Promise<PostResult<T>> {
    let response: Response;
    try {
      response = await fetch(path, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
      });
    } catch {
      return { kind: 'failed' };
    }

    if (!response.headers.has(REVISION)) return { kind: 'failed' };
    if (response.status === 401) return { kind: 'unauthorized' };
    if (response.status === 403) {
      const read = await readJson<{ error?: unknown }>(response);
      return read.ok && read.value?.error === 'pending_approval' ? { kind: 'unauthorized' } : { kind: 'failed' };
    }
    if (response.status === 400) return { kind: 'unreadable', sentence: await readSentence(response) };
    if (!response.ok) return { kind: 'failed' };

    const read = await readJson<T>(response);
    return read.ok && read.value !== null ? { kind: 'ok', body: read.value } : { kind: 'failed' };
  }

  /**
   * A call that is made when the person asks and never queued, whose refusals
   * carry the sentence Hatch gave: a list's key taken, an owner's alone. A 403
   * saying `pending_approval` is the person's sign-in, not a refusal to read out.
   */
  async function send<T>(method: 'POST' | 'PUT' | 'PATCH' | 'DELETE', path: string, body?: unknown): Promise<SendResult<T>> {
    let response: Response;
    try {
      response = await fetch(path, {
        method,
        credentials: 'same-origin',
        headers: body === undefined ? { Accept: 'application/json' } : { Accept: 'application/json', 'Content-Type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
      });
    } catch {
      return { kind: 'no-signal' };
    }

    if (!response.headers.has(REVISION)) return { kind: 'no-signal' };
    if (response.status === 401) return { kind: 'unauthorized' };
    if (response.status === 400 || response.status === 403 || response.status === 409) {
      const sentence = await readSentence(response);
      if (response.status === 403 && isPendingApproval(sentence)) return { kind: 'unauthorized' };
      return { kind: 'refused', status: response.status, sentence };
    }
    if (!response.ok) return { kind: 'failed' };
    // A delete answers 204 with nothing to read: that is the answer, and its body is null.
    if (response.status === 204) return { kind: 'ok', body: null as T };

    const read = await readJson<T>(response);
    return read.ok && read.value !== null ? { kind: 'ok', body: read.value } : { kind: 'failed' };
  }

  /**
   * A multipart upload, such as a file attached to a note: classified as {@link send} is. No `Content-Type` is set,
   * so the browser writes the multipart boundary itself.
   */
  async function upload<T>(path: string, form: FormData): Promise<SendResult<T>> {
    let response: Response;
    try {
      response = await fetch(path, { method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' }, body: form });
    } catch {
      return { kind: 'no-signal' };
    }

    if (!response.headers.has(REVISION)) return { kind: 'no-signal' };
    if (response.status === 401) return { kind: 'unauthorized' };
    if (response.status === 400 || response.status === 403 || response.status === 409) {
      const sentence = await readSentence(response);
      if (response.status === 403 && isPendingApproval(sentence)) return { kind: 'unauthorized' };
      return { kind: 'refused', status: response.status, sentence };
    }
    if (!response.ok) return { kind: 'failed' };

    const read = await readJson<T>(response);
    return read.ok && read.value !== null ? { kind: 'ok', body: read.value } : { kind: 'failed' };
  }

  /**
   * A file Hatch prints, such as a list's report as a PDF: never JSON, so it is read as bytes
   * rather than through {@link call}. `403`, `404` and `503` each carry a sentence of their own
   * - a member refused, a list that is not theirs, and a report that could not be printed.
   */
  async function file(path: string): Promise<FileResult> {
    let response: Response;
    try {
      response = await fetch(path, { credentials: 'same-origin' });
    } catch {
      return { kind: 'no-signal' };
    }

    if (!response.headers.has(REVISION)) return { kind: 'no-signal' };
    if (response.status === 401) return { kind: 'unauthorized' };
    if (response.status === 400 || response.status === 403 || response.status === 404 || response.status === 503) {
      const sentence = await readSentence(response);
      if (response.status === 403 && isPendingApproval(sentence)) return { kind: 'unauthorized' };
      return { kind: 'refused', sentence };
    }
    if (!response.ok) return { kind: 'failed' };

    let blob: Blob;
    try {
      blob = await response.blob();
    } catch {
      return { kind: 'failed' };
    }
    return { kind: 'ok', blob, fileName: response.headers.get('Content-Disposition') };
  }

  /**
   * Signs this device out of Hatch. Any answer that carries `Hatch-Revision`
   * counts as done, a 401 included: Hatch already agrees there is no grant,
   * so that is nothing new. Only a dropped call or one lacking the header -
   * a Wi-Fi sign-in page - is no signal, and leaves it to try again.
   */
  async function signOut(): Promise<boolean> {
    let response: Response;
    try {
      response = await fetch('/api/auth/sign-out', { method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' } });
    } catch {
      return false;
    }
    return response.headers.has(REVISION);
  }

  /**
   * Who Hatch says is at this browser, as the name and kind a database is kept
   * under, and whether the person keeps a clock (`clock`, only where Hatch sent a
   * boolean). A 204, or a kind of none, is a browser Hatch cannot name: signed out.
   */
  async function readMe(): Promise<{ kind: 'ok'; owner: Owner; clock?: boolean } | { kind: 'failed'; reason: CallFailure }> {
    const me = await call<{ kind?: unknown; name?: unknown; clock?: unknown } | null>('/api/me');
    if (me.kind === 'failed') return me;
    if (me.kind !== 'ok' || me.body === null || me.body.kind === 'none') return { kind: 'failed', reason: 'signed-out' };
    if (typeof me.body.kind !== 'string' || typeof me.body.name !== 'string' || me.body.name === '') {
      return { kind: 'failed', reason: 'hatch-failing' };
    }
    const owner = { kind: me.body.kind, name: me.body.name };
    return typeof me.body.clock === 'boolean' ? { kind: 'ok', owner, clock: me.body.clock } : { kind: 'ok', owner };
  }

  return { call, post, send, upload, file, signOut, readMe };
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

/** A `400`'s body is a JSON string or plain text; either is taken as the sentence. */
async function readSentence(response: Response): Promise<string> {
  let text: string;
  try {
    text = await response.text();
  } catch {
    return NO_SENTENCE;
  }
  try {
    const parsed = JSON.parse(text);
    if (typeof parsed === 'string' && parsed.trim()) return parsed;
  } catch {
    // Not JSON: the text itself is the sentence.
  }
  return text.trim() || NO_SENTENCE;
}

/** The 403 of a person Hatch has not yet approved says so in JSON; a refusal of a list's owner is a sentence. */
function isPendingApproval(sentence: string): boolean {
  try {
    const parsed: unknown = JSON.parse(sentence);
    return typeof parsed === 'object' && parsed !== null && (parsed as { error?: unknown }).error === 'pending_approval';
  } catch {
    return false;
  }
}
