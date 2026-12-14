import type { Api, SendResult } from './api';
import type { KeepDb } from './db';

/** What the phone holds of the session running now: the start is what the bar counts from. */
export type HeldWorkSession = { id: string; startedAt: string };

/** The session that just ended, for the card to show until **Done**. Held in memory only. */
export type WorkSessionCard = { id: string; startedAt: string; endedAt: string };

/** How one of the person's own calls ended. Nothing here is queued: each is made when the person asks. */
export type WorkOutcome =
  | { kind: 'ok' }
  /** No signal: nothing was sent, and nothing is kept to send later. */
  | { kind: 'needs-signal' }
  /** Hatch said no, in a sentence of its own. Nothing on the phone changed. */
  | { kind: 'refused'; sentence: string }
  /** Hatch does not know who is asking. */
  | { kind: 'signed-out' }
  /** Hatch answered and it was not an answer to read, or the phone could not keep it. */
  | { kind: 'failed' };

type WireSession = { id: string; startedAt: string; endedAt: string | null };

const isWireSession = (value: unknown): value is WireSession =>
  typeof value === 'object' &&
  value !== null &&
  typeof (value as WireSession).id === 'string' &&
  typeof (value as WireSession).startedAt === 'string' &&
  Number.isFinite(Date.parse((value as WireSession).startedAt)) &&
  ((value as WireSession).endedAt === null || typeof (value as WireSession).endedAt === 'string');

/** The session in an answer of `{ session }`, or undefined where it is not that. */
export function sessionIn(body: unknown): WireSession | null | undefined {
  if (typeof body !== 'object' || body === null || !('session' in body)) return undefined;
  const session = (body as { session: unknown }).session;
  if (session === null) return null;
  return isWireSession(session) ? session : undefined;
}

export type WorkSessionDeps = {
  api: Api;
  db: () => Promise<KeepDb>;
  isOnline: () => boolean;
  /** Tells screens the phone's copy moved. */
  notify: () => void;
  /** True while the phone holds another person's lists: nothing is held, read or sent for them. */
  stranger: () => boolean;
  /** Hatch refused the person's sign-in (a `401`). */
  refuse: () => void;
};

const BASE = '/api/me/work-sessions';

/**
 * The person's work session as Peck keeps it: the one running, on the phone, and the one that just ended,
 * in memory. Clock in, clock out and the two moves are never queued - each needs signal, and with none
 * answers `needs-signal` and does nothing else.
 */
export function createWorkSession({ api, db, isOnline, notify, stranger, refuse }: WorkSessionDeps) {
  let card: WorkSessionCard | null = null;

  /** The session running on this phone, or null: none, another person's phone, or a copy that cannot be read. */
  async function running(): Promise<HeldWorkSession | null> {
    if (stranger()) return null;
    try {
      return (await (await db()).readMeta('workSession')) ?? null;
    } catch {
      return null;
    }
  }

  /** The session that just ended, until **Done**, the next clock-in or a sign-out. */
  const current = (): WorkSessionCard | null => (stranger() ? null : card);

  async function keepRunning(session: HeldWorkSession | null): Promise<boolean> {
    try {
      await (await db()).writeMeta('workSession', session);
      return true;
    } catch {
      return false;
    }
  }

  /** The one shape every call takes: signal, one send, and the refusals read out. */
  async function ask(go: () => Promise<SendResult<unknown>>, kept: (session: WireSession) => Promise<boolean> | boolean): Promise<WorkOutcome> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const sent = await go();
    if (sent.kind === 'no-signal') return { kind: 'needs-signal' };
    if (sent.kind === 'unauthorized') {
      refuse();
      return { kind: 'signed-out' };
    }
    if (sent.kind === 'refused') return { kind: 'refused', sentence: sent.sentence };
    if (sent.kind !== 'ok') return { kind: 'failed' };

    const session = sessionIn(sent.body);
    if (!session) return { kind: 'failed' };
    if (!(await kept(session))) return { kind: 'failed' };
    notify();
    return { kind: 'ok' };
  }

  /** Clocks in now, or at `startedAt`. With one running, Hatch answers that one and its start stands. */
  function clockIn(startedAt?: string): Promise<WorkOutcome> {
    return ask(
      () => api.send('POST', `${BASE}/clock-in`, startedAt === undefined ? {} : { startedAt }),
      async (session) => {
        if (session.endedAt !== null) return false;
        if (!(await keepRunning({ id: session.id, startedAt: session.startedAt }))) return false;
        card = null;
        return true;
      },
    );
  }

  /** Clocks out now, or at `endedAt`. The ended session becomes the card. */
  function clockOut(endedAt?: string): Promise<WorkOutcome> {
    return ask(
      () => api.send('POST', `${BASE}/clock-out`, endedAt === undefined ? {} : { endedAt }),
      async (session) => {
        if (session.endedAt === null) return false;
        if (!(await keepRunning(null))) return false;
        card = { id: session.id, startedAt: session.startedAt, endedAt: session.endedAt };
        return true;
      },
    );
  }

  /** Moves the running session's start to `at`. */
  async function moveStart(at: string): Promise<WorkOutcome> {
    const held = await running();
    if (!held) return { kind: 'failed' };
    return ask(
      () => api.send('PATCH', `${BASE}/${encodeURIComponent(held.id)}`, { startedAt: at }),
      (session) => (session.endedAt === null ? keepRunning({ id: session.id, startedAt: session.startedAt }) : false),
    );
  }

  /** Moves the end of the session on the card to `at`. */
  async function moveEnd(at: string): Promise<WorkOutcome> {
    const ended = current();
    if (!ended) return { kind: 'failed' };
    return ask(
      () => api.send('PATCH', `${BASE}/${encodeURIComponent(ended.id)}`, { endedAt: at }),
      (session) => {
        if (session.endedAt === null) return false;
        card = { id: session.id, startedAt: session.startedAt, endedAt: session.endedAt };
        return true;
      },
    );
  }

  /** **Done**: the card goes. */
  function done(): void {
    if (card === null) return;
    card = null;
    notify();
  }

  /** Sign-out: nothing of the session stays in memory. The database, with the held session in it, is deleted by the caller. */
  function forget(): void {
    card = null;
  }

  return { running, card: current, clockIn, clockOut, moveStart, moveEnd, done, forget };
}

export type WorkSessionKeep = ReturnType<typeof createWorkSession>;
