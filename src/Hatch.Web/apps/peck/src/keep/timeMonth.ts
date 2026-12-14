import type { Api } from './api';

/** What `GET /api/me/work-sessions` is asked for: two days, both inclusive, and the offset (minutes east of UTC) that reads them. */
export type SessionsQuery = { from: string; to: string; offsetMinutes: number };

/** A note of a session, as Hatch holds it. `at` is milliseconds since 1970. */
export type TimeNote = { id: string; at: number; text: string };

/** One work session of the list Hatch answers. Times are milliseconds since 1970; a running session has no end. */
export type TimeSession = { id: string; startedAt: number; endedAt: number | null; purpose: string | null; notes: TimeNote[] };

export type SessionsResult =
  | { kind: 'ok'; sessions: TimeSession[] }
  /** The browser says offline, or Hatch could not be reached. */
  | { kind: 'no-signal' }
  | { kind: 'signed-out' }
  /** Hatch answered and it was not an answer to read. */
  | { kind: 'failed' };

const when = (value: unknown): number | undefined => {
  if (typeof value !== 'string') return undefined;
  const at = Date.parse(value);
  return Number.isFinite(at) ? at : undefined;
};

/** One entry of a session, or undefined where it is not a note this phone can read: another kind, or a part missing. */
function noteIn(value: unknown): TimeNote | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { id, kind, at, text } = value as { id?: unknown; kind?: unknown; at?: unknown; text?: unknown };
  const made = when(at);
  return kind === 'note' && typeof id === 'string' && typeof text === 'string' && made !== undefined ? { id, at: made, text } : undefined;
}

/** One session of an answer, or undefined where a part of it is not what it should be. */
function sessionIn(value: unknown): TimeSession | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { id, startedAt, endedAt, purpose, entries } = value as { id?: unknown; startedAt?: unknown; endedAt?: unknown; purpose?: unknown; entries?: unknown };
  const started = when(startedAt);
  const ended = endedAt === null ? null : when(endedAt);
  if (typeof id !== 'string' || started === undefined || ended === undefined || !Array.isArray(entries)) return undefined;
  if (purpose !== null && purpose !== undefined && typeof purpose !== 'string') return undefined;

  const notes = entries.map(noteIn).filter((note): note is TimeNote => note !== undefined);
  return { id, startedAt: started, endedAt: ended, purpose: purpose ?? null, notes: notes.sort((a, b) => a.at - b.at || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0)) };
}

/**
 * Reads the person's work sessions for some days from Hatch. The phone keeps no copy of past sessions, so it
 * needs signal, is never queued, and nothing of it is kept.
 */
export function createReadSessions({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function readSessions(query: SessionsQuery): Promise<SessionsResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ from: query.from, to: query.to, offsetMinutes: String(query.offsetMinutes) });
    const read = await api.call<{ sessions?: unknown }>(`/api/me/work-sessions?${asked}`);
    if (read.kind === 'failed') return { kind: read.reason === 'hatch-failing' ? 'failed' : read.reason };
    if (read.kind !== 'ok' || typeof read.body !== 'object' || read.body === null || !Array.isArray(read.body.sessions)) return { kind: 'failed' };

    const sessions = read.body.sessions.map(sessionIn);
    return sessions.every((session) => session !== undefined) ? { kind: 'ok', sessions: sessions as TimeSession[] } : { kind: 'failed' };
  };
}
