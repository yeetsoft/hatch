import type { Api } from './api';
import type { WorkOutcome } from './workSession';

/** What `GET /api/me/work-sessions` is asked for: two days, both inclusive, and the offset (minutes east of UTC) that reads them. */
export type SessionsQuery = { from: string; to: string; offsetMinutes: number };

/** A note of a session, as Hatch holds it. `at` is milliseconds since 1970. */
export type TimeNote = { id: string; at: number; text: string };

/**
 * A ticket a session names, as Hatch reads it for the person. A ticket the reader may not see has an empty key,
 * title, type and column, and `landed` false: it is drawn as outside their scope.
 */
export type TimeTicket = { key: string; title: string; type: string; column: string; landed: boolean };

/** The todo a line names, as Hatch shows it to this person. */
export type TodoLineTodo = { key: string; title: string; listKey: string; listName: string };

/** A todo made or finished while a session ran, as a line among its notes. `todo` is null where the person can no longer see the todo. */
export type TodoLine = { id: string; kind: 'todo_made' | 'todo_done'; at: number; todo: TodoLineTodo | null };

/** The rounding a person has chosen for their own sessions' hours: none until they choose one. */
export type RoundingStep = 'none' | 'quarter' | 'half';

/** A todo named on a session's Focus line, read as it stands now. */
export type WorkSessionFocusTodo = { key: string; title: string; listKey: string; listName: string };

/**
 * How much of a session the person spent in Focus (HA-3254): the seconds in all, and the seconds on each
 * todo it was spent on, most seconds first. `todo` is null on the one row holding every todo the caller
 * can no longer see.
 */
export type WorkSessionFocus = { seconds: number; todos: { seconds: number; todo: WorkSessionFocusTodo | null }[] };

/**
 * One work session of the list Hatch answers. Times are milliseconds since 1970; a running session has no
 * end, and no `seconds` or `hours`: Hatch rounds no clock that is still running. `seconds` is exact; `hours`
 * is `seconds` already rounded to the step in force, to two places - Peck does no rounding of its own.
 * `focus` is null where none of the session was spent in Focus, and adds nothing to `seconds` or `hours`.
 */
export type TimeSession = {
  id: string;
  startedAt: number;
  endedAt: number | null;
  purpose: string | null;
  notes: TimeNote[];
  /** The tickets its purpose and notes name, in order of first appearance. */
  tickets: TimeTicket[];
  lines: TodoLine[];
  seconds: number | null;
  hours: number | null;
  focus: WorkSessionFocus | null;
};

export type SessionsResult =
  | { kind: 'ok'; sessions: TimeSession[]; rounding: RoundingStep }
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

/** One ticket of a session, or undefined where it is not one this phone can read. */
function ticketIn(value: unknown): TimeTicket | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { key, title, type, column, landed } = value as { key?: unknown; title?: unknown; type?: unknown; column?: unknown; landed?: unknown };
  if (typeof key !== 'string' || typeof title !== 'string' || typeof type !== 'string' || typeof column !== 'string') return undefined;
  return { key, title, type, column, landed: landed === true };
}

/** The tickets of a session's answer: none where there is no list, and an element that is not a ticket is skipped. */
export const ticketsIn = (value: unknown): TimeTicket[] => (Array.isArray(value) ? value.map(ticketIn).filter((ticket): ticket is TimeTicket => ticket !== undefined) : []);

const isText = (value: unknown): value is string => typeof value === 'string';

/** One entry of a session, or undefined where it is not a todo line this phone can read: another kind, or a part missing. A `todo` of another shape is none. */
export function todoLineIn(value: unknown): TodoLine | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { id, kind, at, todo } = value as { id?: unknown; kind?: unknown; at?: unknown; todo?: unknown };
  const made = when(at);
  if ((kind !== 'todo_made' && kind !== 'todo_done') || typeof id !== 'string' || made === undefined) return undefined;
  const named = typeof todo === 'object' && todo !== null ? (todo as Record<string, unknown>) : null;
  const seen =
    named !== null && isText(named.key) && isText(named.title) && isText(named.listKey) && isText(named.listName)
      ? { key: named.key, title: named.title, listKey: named.listKey, listName: named.listName }
      : null;
  return { id, kind, at: made, todo: seen };
}

const ROUNDING_STEPS: readonly RoundingStep[] = ['none', 'quarter', 'half'];

/** `value` read as `none`, `quarter` or `half`, or undefined where it is none of those. */
const roundingIn = (value: unknown): RoundingStep | undefined => ROUNDING_STEPS.find((step) => step === value);

/** The todo of a Focus line, or undefined where a part of it is not what it should be. */
function focusTodoIn(value: unknown): WorkSessionFocusTodo | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { key, title, listKey, listName } = value as { key?: unknown; title?: unknown; listKey?: unknown; listName?: unknown };
  return typeof key === 'string' && typeof title === 'string' && typeof listKey === 'string' && typeof listName === 'string'
    ? { key, title, listKey, listName }
    : undefined;
}

/** One todo's share of a session's Focus time, or undefined where a part of it is not what it should be. */
function focusTodoEntryIn(value: unknown): { seconds: number; todo: WorkSessionFocusTodo | null } | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { seconds, todo } = value as { seconds?: unknown; todo?: unknown };
  if (typeof seconds !== 'number') return undefined;
  if (todo === null || todo === undefined) return { seconds, todo: null };

  const named = focusTodoIn(todo);
  return named === undefined ? undefined : { seconds, todo: named };
}

/** A session's Focus time, null where it has none, or undefined where a part of it is not what it should be. */
function focusIn(value: unknown): WorkSessionFocus | null | undefined {
  if (value === null || value === undefined) return null;
  if (typeof value !== 'object') return undefined;

  const { seconds, todos } = value as { seconds?: unknown; todos?: unknown };
  if (typeof seconds !== 'number' || !Array.isArray(todos)) return undefined;

  const read = todos.map(focusTodoEntryIn);
  return read.every((entry): entry is { seconds: number; todo: WorkSessionFocusTodo | null } => entry !== undefined)
    ? { seconds, todos: read }
    : undefined;
}

/** One session of an answer, or undefined where a part of it is not what it should be. */
function sessionIn(value: unknown): TimeSession | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { id, startedAt, endedAt, purpose, entries, tickets, seconds, hours, focus } = value as {
    id?: unknown; startedAt?: unknown; endedAt?: unknown; purpose?: unknown; entries?: unknown; tickets?: unknown; seconds?: unknown; hours?: unknown;
    focus?: unknown;
  };
  const started = when(startedAt);
  const ended = endedAt === null ? null : when(endedAt);
  if (typeof id !== 'string' || started === undefined || ended === undefined || !Array.isArray(entries)) return undefined;
  if (purpose !== null && purpose !== undefined && typeof purpose !== 'string') return undefined;
  if (seconds !== null && typeof seconds !== 'number') return undefined;
  if (hours !== null && typeof hours !== 'number') return undefined;
  const readFocus = focusIn(focus);
  if (readFocus === undefined) return undefined;

  const notes = entries.map(noteIn).filter((note): note is TimeNote => note !== undefined);
  const lines = entries.map(todoLineIn).filter((line): line is TodoLine => line !== undefined);
  return {
    id,
    startedAt: started,
    endedAt: ended,
    purpose: purpose ?? null,
    notes: notes.sort((a, b) => a.at - b.at || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0)),
    tickets: ticketsIn(tickets),
    lines: lines.sort((a, b) => a.at - b.at || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0)),
    seconds: seconds ?? null,
    hours: hours ?? null,
    focus: readFocus,
  };
}

/** One session of an answer, read the way the list reads it; undefined where a part of it is not what it should be. */
export const timeSessionIn = sessionIn;

/**
 * Reads the person's work sessions for some days from Hatch. The phone keeps no copy of past sessions, so it
 * needs signal, is never queued, and nothing of it is kept.
 */
export function createReadSessions({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function readSessions(query: SessionsQuery): Promise<SessionsResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ from: query.from, to: query.to, offsetMinutes: String(query.offsetMinutes) });
    const read = await api.call<{ sessions?: unknown; rounding?: unknown }>(`/api/me/work-sessions?${asked}`);
    if (read.kind === 'failed') return { kind: read.reason === 'hatch-failing' ? 'failed' : read.reason };
    if (read.kind !== 'ok' || typeof read.body !== 'object' || read.body === null || !Array.isArray(read.body.sessions)) return { kind: 'failed' };

    const rounding = roundingIn(read.body.rounding);
    if (rounding === undefined) return { kind: 'failed' };
    const sessions = read.body.sessions.map(sessionIn);
    return sessions.every((session) => session !== undefined) ? { kind: 'ok', sessions: sessions as TimeSession[], rounding } : { kind: 'failed' };
  };
}

/**
 * Sets the person's own rounding step. Never queued: with no signal it answers `needs-signal`, and nothing
 * on the phone is kept of it - every read of the sessions carries the step in force.
 */
export function createSetRounding({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function setRounding(step: RoundingStep): Promise<WorkOutcome> {
    if (!isOnline()) return { kind: 'needs-signal' };

    const sent = await api.send<{ step?: unknown }>('PUT', '/api/me/work-sessions/rounding', { step });
    if (sent.kind === 'no-signal') return { kind: 'needs-signal' };
    if (sent.kind === 'unauthorized') return { kind: 'signed-out' };
    if (sent.kind === 'refused') return { kind: 'refused', sentence: sent.sentence };
    if (sent.kind !== 'ok' || roundingIn(sent.body.step) !== step) return { kind: 'failed' };
    return { kind: 'ok' };
  };
}
