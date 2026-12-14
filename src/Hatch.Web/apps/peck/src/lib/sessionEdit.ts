import type { TimeSession } from '../keep/timeMonth';
import type { SessionChange } from '../keep/workSession';
import { fromLocalInput, toLocalInput } from './clockTime';

/**
 * What has been typed into a session's boxes. `null` is a box not typed in: it follows the session as Hatch holds it, so
 * a clock-out made elsewhere shows at once, and what has been typed is kept through a refusal and through a read.
 */
export type Typed = { start: string | null; end: string | null; purpose: string | null };

export const UNTOUCHED: Typed = { start: null, end: null, purpose: null };

/** The three parts of a session that may be changed, and so the places a refusal can stand beside. */
export type Field = 'start' | 'end' | 'purpose';

/** The moment a `datetime-local` value names, or null where it is empty or is no moment. */
const momentOf = (value: string): number | null => fromLocalInput(value)?.getTime() ?? null;

export type SessionEdit = {
  /** What each box holds: what was typed, else the session's own. */
  start: string;
  end: string;
  purpose: string;
  startChanged: boolean;
  /** A running session's end is not Peck's to change: **Clock out** sets it. */
  endChanged: boolean;
  purposeChanged: boolean;
  changed: boolean;
  /** False where a changed time box names no moment, so there is nothing to send. */
  sendable: boolean;
  /** The span as typed, in whole seconds, or null where the typed times are no span. A running session's runs to `now`. */
  span: number | null;
};

/**
 * Reads what is typed against the session. A box is changed only where it names something other than the session's own
 * minute, which is as fine as a `datetime-local` goes, so a session that began at 09:14:37 is not moved by leaving its
 * start alone. The span uses the session's own moment, seconds and all, for a box not changed.
 */
export function editOf(session: TimeSession, typed: Typed, now: number): SessionEdit {
  const running = session.endedAt === null;
  const savedStart = toLocalInput(new Date(session.startedAt));
  const savedEnd = session.endedAt === null ? '' : toLocalInput(new Date(session.endedAt));
  const start = typed.start ?? savedStart;
  const end = typed.end ?? savedEnd;
  const purpose = typed.purpose ?? session.purpose ?? '';

  const startChanged = typed.start !== null && typed.start !== savedStart;
  const endChanged = !running && typed.end !== null && typed.end !== savedEnd;
  const purposeChanged = typed.purpose !== null && typed.purpose !== (session.purpose ?? '');

  const from = startChanged ? momentOf(start) : session.startedAt;
  const to = running ? now : endChanged ? momentOf(end) : session.endedAt;

  return {
    start,
    end,
    purpose,
    startChanged,
    endChanged,
    purposeChanged,
    changed: startChanged || endChanged || purposeChanged,
    sendable: (!startChanged || momentOf(start) !== null) && (!endChanged || momentOf(end) !== null),
    span: from !== null && to !== null && to > from ? Math.floor((to - from) / 1000) : null,
  };
}

/** The change to send: only the parts that changed, times as ISO moments. Empty where nothing did. */
export function changeOf(edit: SessionEdit): SessionChange {
  return {
    ...(edit.startChanged ? { startedAt: (fromLocalInput(edit.start) as Date).toISOString() } : {}),
    ...(edit.endChanged ? { endedAt: (fromLocalInput(edit.end) as Date).toISOString() } : {}),
    ...(edit.purposeChanged ? { purpose: edit.purpose } : {}),
  };
}

/** Where a refusal stands: beside the end if the end changed, else the start, else the purpose. */
export const refusalField = (edit: SessionEdit): Field => (edit.endChanged ? 'end' : edit.startChanged ? 'start' : 'purpose');
