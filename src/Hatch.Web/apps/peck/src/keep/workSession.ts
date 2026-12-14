import type { Api, SendResult } from './api';
import type { KeepDb } from './db';
import { ticketsIn, timeSessionIn, todoLineIn, type TimeSession, type TimeTicket, type TodoLine } from './timeMonth';
import { newId } from './uuid';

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

/** A note of the session running, as Hatch holds it. `at` is milliseconds since 1970. The phone keeps no copy: the form reads these when it opens. */
export type Note = { id: string; at: number; text: string };

/** What the form reads of the notes: all of them, none because no session runs, or why they could not be read. */
export type NotesOutcome =
  | { kind: 'ok'; notes: Note[]; lines: TodoLine[]; tickets: TimeTicket[] }
  /** Hatch says no session is running. */
  | { kind: 'none' }
  | Exclude<WorkOutcome, { kind: 'ok' }>;

/** What a save of a note comes to: the note Hatch wrote, or why nothing was. A refusal keeps the draft, and so does every other. */
/** A file Hatch stored for a note: what the markdown that links it is made from. */
export type UploadOutcome = { kind: 'ok'; attachment: { id: string; fileName: string; contentType: string } } | Exclude<WorkOutcome, { kind: 'ok' }>;

export type AddNoteOutcome = { kind: 'ok'; note: Note } | Exclude<WorkOutcome, { kind: 'ok' }>;

/** What a read of one session comes to: the session, that Hatch has none by that id, or why it could not be read. */
export type ReadSessionOutcome = { kind: 'ok'; session: TimeSession } | { kind: 'missing' } | Exclude<WorkOutcome, { kind: 'ok' }>;

/** What a save of a session's times or purpose comes to: the session Hatch wrote, or why nothing was. A refusal changes nothing. */
export type SaveSessionOutcome = { kind: 'ok'; session: TimeSession } | Exclude<WorkOutcome, { kind: 'ok' }>;

/** A session added after the fact: its own `id` (made once per form), its two moments as ISO strings, and its notes. A note with no `at` lands at the session's end. */
export type SessionToAdd = { id: string; startedAt: string; endedAt: string; purpose?: string; notes: { text: string; at?: string }[] };

/** What adding a session comes to: the session Hatch wrote (or had already written under that `id`), or why nothing was. A refusal writes nothing. */
export type AddSessionOutcome = { kind: 'ok'; session: TimeSession } | Exclude<WorkOutcome, { kind: 'ok' }>;

/** The parts of a session that may change. A part left out is left alone; `purpose: ''` clears it. Times are ISO moments. */
export type SessionChange = { startedAt?: string; endedAt?: string; purpose?: string };

/** The parts of a note that may change. A part left out is left alone. `at` is an ISO moment. */
export type NoteChange = { text?: string; at?: string };

/**
 * The note typed and not saved, kept on this phone for the session it was typed in. `id` is the one its save will
 * send, once a save has been tried: sent again after a dropped answer, Hatch writes no second note. It is dropped
 * where the text changes.
 */
export type NoteDraft = { session: string; text: string; id?: string };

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

/** One note of an answer, or undefined where it is not a note this phone can read: another kind, or a part missing. */
function noteIn(value: unknown): Note | undefined {
  if (typeof value !== 'object' || value === null) return undefined;
  const { id, kind, at, text } = value as { id?: unknown; kind?: unknown; at?: unknown; text?: unknown };
  if (kind !== 'note' || typeof id !== 'string' || typeof text !== 'string' || typeof at !== 'string') return undefined;
  const when = Date.parse(at);
  return Number.isFinite(when) ? { id, at: when, text } : undefined;
}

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

  /** What a send that brought no answer to read comes to; a refusal of the sign-in is told to `refuse`. */
  function notOk(sent: Exclude<SendResult<unknown>, { kind: 'ok' }>): Exclude<WorkOutcome, { kind: 'ok' }> {
    if (sent.kind === 'no-signal') return { kind: 'needs-signal' };
    if (sent.kind === 'unauthorized') {
      refuse();
      return { kind: 'signed-out' };
    }
    if (sent.kind === 'refused') return { kind: 'refused', sentence: sent.sentence };
    return { kind: 'failed' };
  }

  /** The one shape every call takes: signal, one send, and the refusals read out. */
  async function ask(go: () => Promise<SendResult<unknown>>, kept: (session: WireSession) => Promise<boolean> | boolean): Promise<WorkOutcome> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const sent = await go();
    if (sent.kind !== 'ok') return notOk(sent);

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

  /**
   * Every write of the draft, and its clear, goes through this one chain in the order asked, so a write made a
   * moment before a save cannot land after the clear and bring the saved text back.
   */
  let drafting: Promise<unknown> = Promise.resolve();
  function inOrder<T>(work: () => Promise<T>): Promise<T> {
    const next = drafting.then(work, work);
    drafting = next.catch(() => undefined);
    return next;
  }

  /** The draft kept for the session held now; none where it was typed for another, and none where the phone cannot be read. */
  async function readDraft(held: HeldWorkSession): Promise<NoteDraft | null> {
    try {
      const kept = await (await db()).readMeta('noteDraft');
      return kept && kept.session === held.id && typeof kept.text === 'string' ? kept : null;
    } catch {
      return null;
    }
  }

  async function keepDraft(draft: NoteDraft | null): Promise<boolean> {
    try {
      await (await db()).writeMeta('noteDraft', draft);
      return true;
    } catch {
      return false;
    }
  }

  /** The note typed and not saved for the session running, or an empty text. */
  function draft(): Promise<string> {
    return inOrder(async () => {
      const held = await running();
      return held ? ((await readDraft(held))?.text ?? '') : '';
    });
  }

  /** Keeps what is typed, on every change. A blank text is no draft. Screens are not told: it is the box's own text. */
  function setDraft(text: string): Promise<void> {
    return inOrder(async () => {
      const held = await running();
      if (!held) return;
      if (text.trim() === '') {
        await keepDraft(null);
        return;
      }
      const before = await readDraft(held);
      await keepDraft(before !== null && before.text === text && before.id !== undefined ? { session: held.id, text, id: before.id } : { session: held.id, text });
    });
  }

  /** The notes of the session running, read from Hatch. The phone holds none, so this needs signal. */
  async function notes(): Promise<NotesOutcome> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const read = await api.call<unknown>(`${BASE}/running`);
    if (read.kind === 'failed') {
      if (read.reason === 'no-signal') return { kind: 'needs-signal' };
      if (read.reason === 'signed-out') {
        refuse();
        return { kind: 'signed-out' };
      }
      return { kind: 'failed' };
    }
    if (read.kind !== 'ok') return { kind: 'failed' };

    const session = sessionIn(read.body);
    if (session === undefined) return { kind: 'failed' };
    if (session === null) return { kind: 'none' };
    const entries = (session as { entries?: unknown }).entries;
    if (!Array.isArray(entries)) return { kind: 'failed' };
    return {
      kind: 'ok',
      notes: entries.map(noteIn).filter((note): note is Note => note !== undefined),
      lines: entries.map(todoLineIn).filter((line): line is TodoLine => line !== undefined),
      tickets: ticketsIn((session as { tickets?: unknown }).tickets),
    };
  }

  /**
   * Saves a note on the session running. The draft is written with the id the save sends before anything is sent, and a
   * save of the same text again sends that id: where the answer was lost, Hatch writes no second note. Only an answer
   * Hatch gave clears the draft; with none, or a refusal, the text stays.
   */
  async function addNote(text: string): Promise<AddNoteOutcome> {
    const trimmed = text.trim();
    if (trimmed === '' || stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const held = await running();
    if (!held) return { kind: 'failed' };

    const id = await inOrder(async () => {
      const before = await readDraft(held);
      const kept = before !== null && before.id !== undefined && before.text.trim() === trimmed ? before.id : newId();
      // Written first, so a send whose answer is lost is made again under this id.
      return (await keepDraft({ session: held.id, text, id: kept })) ? kept : null;
    });
    if (id === null) return { kind: 'failed' };

    const sent = await api.send('POST', `${BASE}/${encodeURIComponent(held.id)}/entries`, { id, text: trimmed });
    if (sent.kind !== 'ok') return notOk(sent);

    const entry = typeof sent.body === 'object' && sent.body !== null ? noteIn((sent.body as { entry?: unknown }).entry) : undefined;
    if (!entry) return { kind: 'failed' };

    // Cleared only if it is still the draft of this save: a later edit is the person's.
    await inOrder(async () => {
      if ((await readDraft(held))?.id === id) await keepDraft(null);
    });
    return { kind: 'ok', note: entry };
  }

  /**
   * Uploads a file to attach to a note, with no project named. Needs signal and is never queued; the file is not the
   * note's until its link is saved in the note's text, so nothing is kept on the phone.
   */
  async function uploadAttachment(file: Blob, fileName: string): Promise<UploadOutcome> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const form = new FormData();
    form.append('file', file, fileName);
    const sent = await api.upload('/api/attachments', form);
    if (sent.kind !== 'ok') return notOk(sent);

    const body = sent.body as { id?: unknown; fileName?: unknown; contentType?: unknown } | null;
    if (typeof body?.id !== 'string' || typeof body.contentType !== 'string') return { kind: 'failed' };
    return { kind: 'ok', attachment: { id: body.id, fileName: typeof body.fileName === 'string' ? body.fileName : fileName, contentType: body.contentType } };
  }

  /** One send of the pages of a session: signal, one send, and the answer's body or why there is none. */
  async function sendOnce(go: () => Promise<SendResult<unknown>>): Promise<{ kind: 'ok'; body: unknown } | Exclude<WorkOutcome, { kind: 'ok' }>> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };
    const sent = await go();
    return sent.kind === 'ok' ? { kind: 'ok', body: sent.body } : notOk(sent);
  }

  const sessionUrl = (id: string) => `${BASE}/${encodeURIComponent(id)}`;

  /** The `session` of an answer of `{ session }`, as the Time page reads one, with the start as Hatch wrote it. */
  function wholeSessionIn(body: unknown): { session: TimeSession; startedAt: string } | undefined {
    const wire = typeof body === 'object' && body !== null ? (body as { session?: unknown }).session : undefined;
    const session = timeSessionIn(wire);
    return session === undefined ? undefined : { session, startedAt: (wire as { startedAt: string }).startedAt };
  }

  /** One session of the person's, with its notes, read from Hatch. The phone holds no copy, so this needs signal. */
  async function readSession(id: string): Promise<ReadSessionOutcome> {
    if (stranger()) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'needs-signal' };

    const read = await api.call<unknown>(sessionUrl(id));
    if (read.kind === 'missing') return { kind: 'missing' };
    if (read.kind === 'failed') {
      if (read.reason === 'no-signal') return { kind: 'needs-signal' };
      if (read.reason === 'signed-out') {
        refuse();
        return { kind: 'signed-out' };
      }
      return { kind: 'failed' };
    }
    if (read.kind !== 'ok') return { kind: 'failed' };

    const whole = wholeSessionIn(read.body);
    return whole ? { kind: 'ok', session: whole.session } : { kind: 'failed' };
  }

  /**
   * Changes a session's start, end or purpose; only what is in `change` is sent. The copy held follows what Hatch
   * answered: the running session's start moves, and one the change ended is no longer held as running.
   */
  async function saveSession(id: string, change: SessionChange): Promise<SaveSessionOutcome> {
    const sent = await sendOnce(() => api.send('PATCH', sessionUrl(id), change));
    if (sent.kind !== 'ok') return sent;

    const whole = wholeSessionIn(sent.body);
    if (!whole) return { kind: 'failed' };

    const held = await running();
    if (held?.id === id) {
      const kept = await keepRunning(whole.session.endedAt === null ? { id, startedAt: whole.startedAt } : null);
      if (!kept) return { kind: 'failed' };
    }
    if (card?.id === id && whole.session.endedAt !== null) {
      card = { id, startedAt: new Date(whole.session.startedAt).toISOString(), endedAt: new Date(whole.session.endedAt).toISOString() };
    }
    notify();
    return { kind: 'ok', session: whole.session };
  }

  /** Deletes a session and its notes. If it is the one held as running, or the one on the card, that goes too. */
  async function deleteSession(id: string): Promise<WorkOutcome> {
    const sent = await sendOnce(() => api.send('DELETE', sessionUrl(id)));
    if (sent.kind !== 'ok') return sent;

    const held = await running();
    if (held?.id === id && !(await keepRunning(null))) return { kind: 'failed' };
    if (card?.id === id) card = null;
    notify();
    return { kind: 'ok' };
  }

  /**
   * Adds a whole session after the fact, with its notes, in one send. `id` is the session's own: a form that keeps one
   * until something it holds changes sends it again after a lost answer, and Hatch writes no second session. Never
   * queued: with no signal it answers `needs-signal`. The offset sent is the phone's own at the session's start, so a
   * refusal words the session it runs into in the person's clock.
   */
  async function addSession(add: SessionToAdd): Promise<AddSessionOutcome> {
    const offsetMinutes = 0 - new Date(add.startedAt).getTimezoneOffset();
    const purpose = add.purpose?.trim();
    const sent = await sendOnce(() =>
      api.send('POST', BASE, {
        id: add.id,
        startedAt: add.startedAt,
        endedAt: add.endedAt,
        ...(purpose ? { purpose } : {}),
        notes: add.notes.filter((note) => note.text.trim() !== ''),
        offsetMinutes,
      }),
    );
    if (sent.kind !== 'ok') return sent;

    const whole = wholeSessionIn(sent.body);
    if (!whole) return { kind: 'failed' };
    notify();
    return { kind: 'ok', session: whole.session };
  }

  /**
   * Adds a note to a session, running or ended, at `at`. `id` is the note's own: a form that keeps one for as long
   * as it is open sends it again after a lost answer, and Hatch writes no second note.
   */
  async function addNoteAt(id: string, note: { text: string; at: string; id?: string }): Promise<AddNoteOutcome> {
    const text = note.text.trim();
    if (text === '') return { kind: 'failed' };
    const sent = await sendOnce(() => api.send('POST', `${sessionUrl(id)}/entries`, { id: note.id ?? newId(), text, at: note.at }));
    if (sent.kind !== 'ok') return sent;

    const entry = typeof sent.body === 'object' && sent.body !== null ? noteIn((sent.body as { entry?: unknown }).entry) : undefined;
    return entry ? { kind: 'ok', note: entry } : { kind: 'failed' };
  }

  /** Changes a note's text or time. Only what is in `change` is sent; Hatch keeps the time inside the session. */
  async function changeNote(id: string, noteId: string, change: NoteChange): Promise<AddNoteOutcome> {
    const sent = await sendOnce(() => api.send('PATCH', `${sessionUrl(id)}/entries/${encodeURIComponent(noteId)}`, change));
    if (sent.kind !== 'ok') return sent;

    const entry = typeof sent.body === 'object' && sent.body !== null ? noteIn((sent.body as { entry?: unknown }).entry) : undefined;
    return entry ? { kind: 'ok', note: entry } : { kind: 'failed' };
  }

  /** Deletes one note of a session. */
  async function deleteNote(id: string, noteId: string): Promise<WorkOutcome> {
    const sent = await sendOnce(() => api.send('DELETE', `${sessionUrl(id)}/entries/${encodeURIComponent(noteId)}`));
    return sent.kind === 'ok' ? { kind: 'ok' } : sent;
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

  return { running, card: current, clockIn, clockOut, moveStart, moveEnd, done, forget, notes, addNote, uploadAttachment, draft, setDraft, readSession, saveSession, deleteSession, addSession, addNoteAt, changeNote, deleteNote };
}

export type WorkSessionKeep = ReturnType<typeof createWorkSession>;
