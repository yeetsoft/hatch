import { createApi, type FileResult, type SendResult } from './api';
import { waitingFor, type AskedByValue, type Aside, type ChangeInput, type MakeFields, type QueuedChange, type Waiting } from './changes';
import { openKeepDb, STEPS, type Held, type KeepDb, type MeetingMove, type NewChange, type StretchMove } from './db';
import { createFindTickets, type FindOptions, type FindResult } from './findTickets';
import { createHandoffHold, type HandoffHold } from './handoffHold';
import { createSentHold, type SentHold } from './sentHold';
import { repeatBody } from '../lib/repeatAsk';
import { addNote, addPerson as addPersonTo, begin as beginMeeting, NAME_MOST, toggleAsking, type Meeting, type Person as Asker } from './meeting';
import { lay } from './overlay';
import { createPickTimer, type Decision } from './pickTimer';
import { prepare } from './prepare';
import { createRefresh } from './refresh';
import { createDownloadMonthCsv } from './monthCsv';
import { createDownloadReportPdf, createReadReport, type ReportResult } from './report';
import { createReadMonthTickets, type MonthTicketsQuery, type MonthTicketsResult } from './monthTickets';
import { createReadSessions, createSetRounding, type RoundingStep, type SessionsQuery, type SessionsResult } from './timeMonth';
import type { Reader, ReportQuery } from '../lib/reportPeriod';
import { discard, resend, resolveClash } from './resolveClash';
import { createSend, type Locks } from './send';
import { clearMarker as clearSessionMarker, readMarker, writeMarker, type Leaving, type Marker, type Session } from './signOut';
import { asks, begin, counted, cut, elapsed, endAt, lastActiveFor, MIN_SECONDS, type Answer, type Owed, type Stretch } from './stretch';
import type { Failure, KeptList, KeptProject, Owner, ShownList, ShownTodo, Status, Stranger } from './types';
import { newId } from './uuid';
import { createWorkSession, type WorkOutcome } from './workSession';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { clearPeckDatabase } from '@hatch/ui/peckPhone';
import type { LingerTimers } from '../lib/linger';
import { resolveTodo } from '../lib/todoRef';

/** How a call made when the person asked, and never queued, ended. */
export type CallOutcome =
  | { kind: 'ok' }
  /** Hatch said no, in its own sentence. `status` is its `400`, `403` or `409`. */
  | { kind: 'refused'; status: number; sentence: string }
  /** No signal: nothing was sent, and nothing is kept to send later. */
  | { kind: 'no-signal' }
  /** Hatch does not know who is asking. */
  | { kind: 'signed-out' }
  /** Hatch answered and it was not an answer to read. */
  | { kind: 'failed' };

/** One person Hatch lists for an assignee. */
export type Person = { id: string; name: string };

/** One of the caller's own live keys, as the agent picker offers it: its id and name. */
export type OwnKey = { id: string; name: string };
/** One stretch owed an answer, with the title of the todo it ran on. */
export type OwedShown = Owed & { title: string };

export type KeepDeps = {
  fetch: typeof globalThis.fetch;
  indexedDB: IDBFactory;
  /** `localStorage`, scoped to the one key the signed-out marker lives at. */
  session: Session;
  /** `navigator.storage`; absent where the browser has none. */
  storage?: Pick<StorageManager, 'persist'> | undefined;
  now: () => Date;
  /** The id of a new change; a UUID. */
  newId?: () => string;
  /** Opens the line to Peck's other windows, when first wanted; answers nothing where the browser has none. */
  channel?: () => KeepChannel | undefined;
  /** `navigator.locks`; absent where the browser has none, which sends from every window. */
  locks?: Locks | undefined;
  /** The sender's wait between retries; defaults to `setTimeout` and is injected by a test. */
  wait?: (ms: number, signal: AbortSignal) => Promise<void>;
  /** `navigator.onLine`; defaults to always online where a test injects none. */
  onLine?: () => boolean;
  /** The clock of the five seconds to undo a choice; defaults to `globalThis` and is injected by a test. */
  timers?: LingerTimers;
};

/** What `keep/` needs of a `BroadcastChannel`: what one window posts, every other one hears. */
export type KeepChannel = {
  postMessage(message: unknown): void;
  addEventListener(type: 'message', listener: () => void): void;
};

/** The parts of a page that say when to look again. `window` fits. */
export type KeepPage = {
  addEventListener: Window['addEventListener'];
  removeEventListener: Window['removeEventListener'];
  document: Pick<Document, 'visibilityState' | 'addEventListener' | 'removeEventListener'>;
};

/** How often Peck looks again while it is open and in front. */
export const REFRESH_EVERY_MS = 60_000;

/**
 * The phone's copy of every list the person is in, and the queue of changes
 * waiting to be sent. Screens read both here, make every change here, and are
 * told when either moves; nothing else in Peck calls Hatch or writes to the database.
 */
export function createKeep(deps: KeepDeps) {
  const { now } = deps;
  // The database and storage are read from `deps` when used, not when this is made.
  const api = createApi(deps.fetch);

  const isOnline = deps.onLine ?? (() => true);

  // A connection another tab closed is dropped, so the next read opens a fresh one.
  let opening: Promise<KeepDb> | null = null;
  // Once a marker is written, nothing here reads or writes the database again.
  const db = () => {
    if (readMarker(deps.session) !== 'none') return Promise.reject(new Error('Peck has signed out of Hatch on this phone'));
    return (opening ??= openKeepDb(deps.indexedDB, STEPS, () => (opening = null)).catch((error) => {
      opening = null;
      throw error;
    }));
  };

  const refreshOnce = createRefresh({ api, db, now });
  const send = createSend({ api, db, now, locks: deps.locks, channel: () => otherWindows(), changed: notify, refresh, wait: deps.wait, guard: allowed });

  let status: Status = { lastTried: null, failure: null };
  let version = 0;
  const listeners = new Set<() => void>();

  function notify() {
    version++;
    for (const listener of [...listeners]) listener();
  }

  // Hatch refused a call (a 401, or a 403 saying `pending_approval`). It stays set until Hatch names somebody again,
  // and nothing here clears the phone for it: the copy and the queue wait for the person to sign in.
  let refused = false;
  // Whether the person Hatch names now is the one the database was made for, as of the last look.
  let verified = false;
  // Set when somebody else signed in to a phone holding another person's lists.
  let stranger: Stranger | null = null;

  function markRefused(is: boolean) {
    if (refused === is) return;
    refused = is;
    notify();
  }

  // Opened once, and not when this is made, so a test or a build step that imports it holds nothing open.
  let line: { channel: KeepChannel | undefined } | null = null;
  function otherWindows(): KeepChannel | undefined {
    if (!line) {
      line = { channel: deps.channel?.() };
      line.channel?.addEventListener('message', notify);
    }
    return line.channel;
  }

  const shown = (row: KeptList, held: Held): ShownList => ({ ...row, full: lay(row.full, held.changes, held.aside, held.owner) });

  /**
   * Every list as a screen reads it: the copy with the queue laid over it, and a
   * hand-off still inside its five seconds laid on top of the queue. `change` never
   * reads these, but the lists laid without the hold: its `was` is who had the todo
   * before the hand-off, and the hand-off's own assignee would never clash.
   */
  async function shownLists(): Promise<ShownList[]> {
    // Another person's lists are not shown to this one.
    if (stranger) return [];
    // Read before the queue, so a frame can double what is held and queued but never lack both.
    const holds = [handoffHold.current(), sentHold.current()].filter((one): one is NonNullable<typeof one> => one !== null);
    const held = await (await db()).readHeld();
    const without = held.lists.map((row) => shown(row, held));
    if (holds.length === 0) return without;

    const prepared: QueuedChange[] = [];
    for (const hold of holds) {
      try {
        // After the others, so each is laid in the order they were made: the hand-off and the mark never read one another.
        prepared.push({ ...prepare(hold, without), id: '', seq: Number.MAX_SAFE_INTEGER - holds.length + prepared.length, madeAt: now().getTime() } as QueuedChange);
      } catch {
        // The todo is gone: nothing of that hold shows.
      }
    }
    if (prepared.length === 0) return without;
    return held.lists.map((row) => ({ ...row, full: lay(row.full, [...held.changes, ...prepared], held.aside, held.owner) }));
  }

  async function shownList(key: string): Promise<ShownList | undefined> {
    return (await shownLists()).find((list) => list.key === key);
  }

  /**
   * The one way Peck changes anything. The change is saved on the phone before
   * this answers, and what a screen reads shows it from then on. A change naming
   * a list or a todo the phone does not hold is refused, and nothing is saved.
   */
  async function change(input: ChangeInput): Promise<QueuedChange> {
    // No change is ever made under another person's name.
    if (stranger) throw new Error('Peck holds another person’s lists on this phone');
    const added = await (await db()).addChange((held) => ({
      ...prepare(input, held.lists.map((row) => shown(row, held))),
      id: (deps.newId ?? newId)(),
      madeAt: now().getTime(),
    }));
    notify();
    void kickSend();
    otherWindows()?.postMessage('changed');
    return added;
  }

  /** The todo a stretch names, in whichever list holds it now; by its key or, for one made here, the id of its make. */
  function holding(held: Held, ref: string): { list: ShownList; todo: ShownTodo } | undefined {
    for (const row of held.lists) {
      const list = shown(row, held);
      const todo = resolveTodo(list, ref);
      if (todo) return { list, todo };
    }
    return undefined;
  }

  /**
   * What ending `stretch` at `at` does: the change it queues, where it ran long enough, and what is banked
   * after. A todo no list holds any more (the list was left) ends the stretch into nothing, so it is never
   * stuck. A stretch that ran long is not kept yet: `owe` is what it waits on an answer with, and `banked`
   * does not grow, since nothing of it is kept until then.
   */
  function ending(held: Held, stretch: Stretch, at: number, closedAt?: string | null): { add?: NewChange; owe?: Owed; banked: number } {
    const found = holding(held, stretch.todo);
    if (!found) return { banked: stretch.banked };
    const end = endAt({ closedAt, now: at }, stretch);
    const { change, banked } = cut(stretch, end);
    if (!change) return { banked };
    if (asks(change.ranSeconds)) {
      return {
        banked: stretch.banked,
        owe: {
          id: (deps.newId ?? newId)(),
          list: found.list.key,
          todo: found.todo.key,
          startedAt: stretch.startedAt,
          endedAt: end,
          lastActiveAt: lastActiveFor(stretch, end),
          ranSeconds: change.ranSeconds,
        },
      };
    }
    return { banked, add: { kind: 'time', list: found.list.key, id: (deps.newId ?? newId)(), madeAt: end, todo: found.todo.key, ...change } };
  }

  /** Runs one move of the stretch, then tells screens and, where it queued a change, the sender and the other windows. */
  async function moveStretch(build: (held: Held, stretch: Stretch | undefined, owed: Owed[], clock: boolean) => StretchMove | undefined): Promise<StretchMove | undefined> {
    // No time is ever kept under another person's name.
    if (stranger) throw new Error('Peck holds another person’s lists on this phone');
    const moved = await (await db()).changeStretch(build);
    notify();
    if (moved?.add) {
      void kickSend();
      otherWindows()?.postMessage('changed');
    }
    return moved;
  }

  /** The stretch open now, or undefined where none is, or the phone holds another person's lists. */
  const stretch = async (): Promise<Stretch | undefined> => (stranger ? undefined : (await db()).readMeta('stretch'));

  /**
   * Opens a stretch on a todo, ending any open one on another todo at now. Opening it on the todo already
   * open changes nothing, as a reload does. `banked` is what a screen carries over from earlier stretches.
   * Opens nothing while any stretch is owed an answer, or where ending the open one just made it one: the
   * next todo's clock does not start until the sheet is answered.
   */
  async function openStretch(list: string, todo: string, banked = 0): Promise<void> {
    const at = now().getTime();
    await moveStretch((held, open, owed, clock) => {
      // With the clock off nothing starts, whatever opened focus. Read in the transaction that would write.
      if (!clock) return undefined;
      const target = holding(held, todo);
      if (!target) throw new Error(`The phone holds no todo ${todo}.`);
      const same = open && (open.todo === todo || holding(held, open.todo)?.todo.key === target.todo.key);
      if (open && same && owed.length === 0) return undefined;
      const ended = open ? ending(held, open, at) : undefined;
      const grown = ended?.owe ? [...owed, ended.owe] : owed;
      if (grown.length > 0) return { stretch: null, ...(grown !== owed ? { owed: grown } : {}) };
      return { stretch: begin(list, todo, at, banked), ...(ended?.add ? { add: ended.add } : {}) };
    });
  }

  /** Whether the person keeps a clock: true where the phone holds no value, and for a stranger's phone, which keeps none. */
  async function clockOn(): Promise<boolean> {
    if (stranger) return true;
    return ((await (await db()).readMeta('clock'))?.on) ?? true;
  }

  /**
   * Turns the clock on or off, for every device, in one transaction. Off ends the open stretch the way a pause
   * does, into a `time` change or an owed stretch, and then queues the `clock` change after it. A toggle to
   * the value already held queues nothing.
   */
  async function setClock(on: boolean): Promise<void> {
    const at = now().getTime();
    await moveStretch((held, open, owed, clock) => {
      if (clock === on) return undefined;
      const clockChange: NewChange = { kind: 'clock', on, list: '', id: (deps.newId ?? newId)(), madeAt: at };
      if (on || !open) return { stretch: open ?? null, clock: on, add: clockChange };
      const ended = ending(held, { ...open, lastActiveAt: at }, at);
      if (ended.owe) return { stretch: null, clock: on, owed: [...owed, ended.owe], add: clockChange };
      return { stretch: null, clock: on, add: ended.add ? [ended.add, clockChange] : clockChange };
    });
  }

  /** Ends the open stretch at now, queueing it where it ran long enough, or owing it where it ran long. Answers the seconds banked this sitting, with it. */
  async function pauseStretch(): Promise<number> {
    const at = now().getTime();
    let banked = 0;
    await moveStretch((held, open, owed) => {
      if (!open) return undefined;
      // A pause is itself a moment the person did something, so an owed stretch's time defaults to all of it.
      const ended = ending(held, { ...open, lastActiveAt: at }, at);
      banked = ended.banked;
      if (ended.owe) return { stretch: null, owed: [...owed, ended.owe] };
      return { stretch: null, ...(ended.add ? { add: ended.add } : {}) };
    });
    return banked;
  }

  /**
   * Ends the open stretch, queueing it where it ran long enough, or owing it where it ran long. A todo closed
   * elsewhere is ended at its `closedAt`. Ended twice, as two tabs may, it is one change: the second finds
   * nothing open.
   */
  async function endStretch({ closedAt }: { closedAt?: string | null } = {}): Promise<void> {
    const at = now().getTime();
    await moveStretch((held, open, owed) => {
      if (!open) return undefined;
      const ended = ending(held, open, at, closedAt);
      if (ended.owe) return { stretch: null, owed: [...owed, ended.owe] };
      return { stretch: null, ...(ended.add ? { add: ended.add } : {}) };
    });
  }

  /** Sets `lastActiveAt` to now on the open stretch; does nothing where none is open. */
  async function touchStretch(): Promise<void> {
    const at = now().getTime();
    await moveStretch((_held, open) => {
      if (!open) return undefined;
      return { stretch: { ...open, lastActiveAt: at } };
    });
  }

  /**
   * The stretches waiting on an answer, oldest first, each with its todo's
   * title from the phone's own copy. One whose todo no list holds any more is
   * dropped, as a stretch left open is on a launch.
   */
  async function owed(): Promise<OwedShown[]> {
    if (stranger) return [];
    const list = (await (await db()).readMeta('owed')) ?? [];
    if (list.length === 0) return [];
    const held = await (await db()).readHeld();
    const kept: OwedShown[] = [];
    const remaining: Owed[] = [];
    for (const row of list) {
      const found = holding(held, row.todo);
      if (!found) continue;
      kept.push({ ...row, title: found.todo.title });
      remaining.push(row);
    }
    if (remaining.length !== list.length) await (await db()).writeMeta('owed', remaining).catch(() => undefined);
    return kept.sort((a, b) => a.startedAt - b.startedAt);
  }

  /**
   * Answers an owed stretch: the entry goes, and where what it counts is above
   * nothing, a `time` change is queued for it. A second answer for the same id
   * finds nothing, as two windows may.
   */
  async function answerOwed(id: string, answer: Answer): Promise<void> {
    if (stranger) throw new Error('Peck holds another person’s lists on this phone');
    await moveStretch((_held, open, list) => {
      const row = list.find((one) => one.id === id);
      if (!row) return undefined;
      const left = list.filter((one) => one.id !== id);
      const seconds = counted(row, answer);
      if (seconds <= 0) return { stretch: open ?? null, owed: left };
      const add: NewChange = {
        kind: 'time',
        list: row.list,
        id: (deps.newId ?? newId)(),
        madeAt: row.endedAt,
        todo: row.todo,
        startedAt: new Date(row.startedAt).toISOString(),
        ranSeconds: row.ranSeconds,
        ...(seconds < row.ranSeconds ? { countedSeconds: seconds } : {}),
      };
      return { stretch: open ?? null, owed: left, add };
    });
  }

  /** Runs one move of the meeting, then tells screens and, where it queued a change, the sender and the other windows. */
  async function moveMeeting(build: (held: Held, meeting: Meeting | undefined) => MeetingMove | undefined): Promise<MeetingMove | undefined> {
    // No meeting is ever kept under another person's name.
    if (stranger) throw new Error('Peck holds another person’s lists on this phone');
    const moved = await (await db()).changeMeeting(build);
    notify();
    if (moved) otherWindows()?.postMessage('changed');
    if (moved?.add) void kickSend();
    return moved;
  }

  /** The meeting running now, or undefined where none is, or the phone holds another person's lists. */
  const meeting = async (): Promise<Meeting | undefined> => (stranger ? undefined : (await db()).readMeta('meeting'));

  /**
   * Starts a meeting on a list the phone holds. Where one is running already it throws, unless `replace` says
   * to end that one: only one runs at a time. A blank name, or one over `NAME_MOST` characters, is refused.
   */
  async function startMeeting(list: string, name: string, { replace = false }: { replace?: boolean } = {}): Promise<void> {
    const at = now().getTime();
    const trimmed = name.trim();
    await moveMeeting((held, running) => {
      if (trimmed === '' || trimmed.length > NAME_MOST) throw new Error('A meeting needs a name of up to ' + NAME_MOST + ' characters.');
      if (!held.lists.some((row) => row.key === list)) throw new Error(`The phone holds no list ${list}.`);
      if (running && !replace) throw new Error('A meeting is already running.');
      return { meeting: beginMeeting(list, trimmed, at) };
    });
  }

  /** Ends the running meeting. Its todos stay where they were made. Ended twice, as two tabs may, it is ended once. */
  const endMeeting = async (): Promise<void> => {
    await moveMeeting((_, running) => (running ? { meeting: null } : undefined));
  };

  /** Taps a person: they are asking, or, where they already were, nobody is. */
  const chooseAsker = async (name: string): Promise<void> => {
    await moveMeeting((_, running) => (running ? { meeting: toggleAsking(running, name) } : undefined));
  };

  /** Adds a person to the meeting and makes them the one asking. */
  const addPerson = async (person: Asker): Promise<void> => {
    await moveMeeting((_, running) => (running ? { meeting: addPersonTo(running, person) } : undefined));
  };

  /**
   * Makes a todo in the running meeting's list as `change` does, and notes it on the meeting in the same
   * transaction: both are kept or neither. Throws where no meeting runs, or the phone does not hold the list.
   */
  async function makeInMeeting(fields: MakeFields): Promise<{ id: string }> {
    const id = (deps.newId ?? newId)();
    const madeAt = now().getTime();
    await moveMeeting((held, running) => {
      if (!running) throw new Error('No meeting is running.');
      const add = { ...prepare({ kind: 'make', list: running.list, fields }, held.lists.map((row) => shown(row, held))), id, madeAt } as NewChange;
      return { meeting: addNote(running, { id, at: madeAt, title: fields.title }), add };
    });
    return { id };
  }

  /**
   * Counts a todo as asked again in the running meeting: a repeat-ask comment on it, queued as `change` would, and a note on the
   * meeting in the same transaction, both kept or neither. `title` is the line as typed, for the note; the comment's id is the note's.
   * Throws where no meeting runs, or the phone does not hold the todo.
   */
  async function countInMeeting({ todo, title, repeat }: { todo: string; title: string; repeat: { askedBy?: AskedByValue; meeting?: string } }): Promise<{ id: string }> {
    const id = (deps.newId ?? newId)();
    const madeAt = now().getTime();
    await moveMeeting((held, running) => {
      if (!running) throw new Error('No meeting is running.');
      const add = { ...prepare({ kind: 'comment', todo, body: repeatBody(repeat), repeat }, held.lists.map((row) => shown(row, held))), id, madeAt } as NewChange;
      return { meeting: addNote(running, { id, at: madeAt, title, again: { todo } }), add };
    });
    return { id };
  }

  /** What a choice becomes once its five seconds are up: a pick, queued and sent like any change. */
  function resolveNow(decision: Decision) {
    void (async () => {
      try {
        const wrote = await (
          await db()
        ).resolvePick((held) =>
          resolveClash(held, decision.asideId, decision.field, decision.keep, {
            id: (deps.newId ?? newId)(),
            madeAt: now().getTime(),
            list: '',
            kind: 'pick',
            change: decision.asideId,
            field: decision.field,
            keep: decision.keep,
          }),
        );
        notify();
        if (!wrote) return;
        void kickSend();
        otherWindows()?.postMessage('changed');
      } catch {
        // The phone's own storage failing is HA-3061's to tell; the question is still there to ask again.
      }
    })();
  }

  const timers: LingerTimers = deps.timers ?? {
    setTimeout: (run, ms) => globalThis.setTimeout(run, ms),
    clearTimeout: (handle) => globalThis.clearTimeout(handle as number),
  };
  const pickTimer = createPickTimer({ commit: resolveNow, timers });
  const handoffHold = createHandoffHold({ commit: change, timers });
  handoffHold.subscribe(notify);
  /** A hand-off held for five seconds to undo, and queued when they are up. A stranger holds none, and a todo the phone does not hold is refused, as `change` does. */
  const handoff: HandoffHold = {
    ...handoffHold,
    hold: async (input) => {
      if (stranger) throw new Error('Peck holds another person’s lists on this phone');
      const held = await (await db()).readHeld();
      prepare(
        input,
        held.lists.map((row) => shown(row, held)),
      );
      await handoffHold.hold(input);
    },
  };

  const sentHold = createSentHold({ commit: change, timers });
  sentHold.subscribe(notify);
  /** Saying a draft was sent, held for five seconds to undo, and queued when they are up. Sends nothing. A stranger holds none, and a todo the phone does not hold is refused, as `change` does. */
  const sent: SentHold = {
    ...sentHold,
    hold: async (input) => {
      if (stranger) throw new Error('Peck holds another person’s lists on this phone');
      const held = await (await db()).readHeld();
      prepare(
        input,
        held.lists.map((row) => shown(row, held)),
      );
      await sentHold.hold(input);
    },
  };

  /** Queues whatever is still inside its five seconds: a hand-off and a mark are each held on their own. */
  const flushHolds = (): Promise<void> => Promise.all([handoffHold.flush(), sentHold.flush()]).then(() => undefined);

  /** Resolves a set-aside row with `build`, then tells screens, here and in the other windows. */
  async function resolveAside(build: (held: Held) => ReturnType<typeof resend>, kick: boolean): Promise<void> {
    const wrote = await (await db()).resolvePick(build);
    notify();
    if (!wrote) return;
    if (kick) void kickSend();
    otherWindows()?.postMessage('changed');
  }

  const readChanges = async (): Promise<QueuedChange[]> => (stranger ? [] : (await db()).readChanges());
  const readAside = async (): Promise<Aside[]> => (stranger ? [] : (await (await db()).readHeld()).aside);

  /**
   * Whether it is right to call Hatch with what this phone holds. A phone Hatch
   * refused is asked once who is there; one whose owner is not who answers sends
   * nothing and shows nothing, and is held for the person to choose what to do.
   * A database with no owner yet has nothing to compare, and the first refresh
   * writes one.
   */
  async function allowed(): Promise<boolean> {
    if (stranger) return false;
    if (verified && !refused) return true;

    let owner: Owner | undefined;
    try {
      owner = await (await db()).readMeta('owner');
    } catch {
      // The database failing is `refresh`'s to report.
      return true;
    }
    if (owner === undefined && !refused) return true;

    const me = await api.readMe();
    if (me.kind === 'failed') {
      status = { lastTried: now().getTime(), failure: me.reason };
      // Not knowing who is there is no reason to send. A refusal is remembered; the rest is tried again.
      if (me.reason === 'signed-out') markRefused(true);
      notify();
      return false;
    }

    markRefused(false);
    if (owner === undefined || (owner.kind === me.owner.kind && owner.name === me.owner.name)) {
      verified = true;
      return true;
    }

    await holdStranger(owner, me.owner);
    return false;
  }

  async function holdStranger(owner: Owner, current: Owner) {
    send.halt();
    let unsent = 0;
    try {
      const held = await (await db()).readHeld();
      unsent = held.changes.length + held.aside.length;
    } catch {
      // The count is a courtesy: the choice is offered without it.
    }
    stranger = { owner, now: current, unsent };
    notify();
  }

  /** What a call that is made when asked, and not queued, came to; the copy is read again after `ok`. */
  async function asked<T>(go: () => Promise<SendResult<T>>): Promise<CallOutcome> {
    if (stranger) return { kind: 'failed' };
    if (!isOnline()) return { kind: 'no-signal' };
    const result = await go();
    if (result.kind === 'unauthorized') {
      markRefused(true);
      return { kind: 'signed-out' };
    }
    if (result.kind !== 'ok') return result;
    await refresh();
    notify();
    return { kind: 'ok' };
  }

  /** Makes a list, with the person as its owner, and remembers it as the one used last. Needs signal and is never queued. */
  async function makeList(key: string, name: string): Promise<CallOutcome> {
    const outcome = await asked(() => api.send('POST', '/api/lists', { key, name }));
    if (outcome.kind !== 'ok') return outcome;
    // The key is the server's upper-cased one.
    await (await db()).writeMeta('lastList', key.trim().toUpperCase()).catch(() => undefined);
    notify();
    return outcome;
  }

  /** Adds a person to a list, as a member. An owner's alone, which Hatch says. Needs signal and is never queued. */
  const addMember = (list: string, personId: string): Promise<CallOutcome> =>
    asked(() => api.send('PUT', `/api/lists/${encodeURIComponent(list)}/members/${encodeURIComponent(personId)}`, { role: 'member' }));

  /** Takes a person off a list. An owner's alone, and never the last owner. Needs signal and is never queued. */
  const removeMember = (list: string, personId: string): Promise<CallOutcome> =>
    asked(() => api.send('DELETE', `/api/lists/${encodeURIComponent(list)}/members/${encodeURIComponent(personId)}`));

  /** Everybody Hatch lists for an assignee who is a person: the ones a list could add. Null with no signal or no answer. */
  async function readPeople(): Promise<Person[] | null> {
    if (stranger || !isOnline()) return null;
    const read = await api.call<{ assignees?: { kind?: unknown; id?: unknown; name?: unknown }[] }>('/api/assignees');
    if (read.kind !== 'ok' || !Array.isArray(read.body?.assignees)) return null;
    return read.body.assignees.flatMap((one) =>
      one.kind === 'person' && typeof one.id === 'string' && typeof one.name === 'string' ? [{ id: one.id, name: one.name }] : [],
    );
  }

  /**
   * The caller's own live keys, as the agent picker offers them: every entry `GET /api/runners`
   * gives whose `yours` is true, that carries an `apiKeyId`, and whose `revokedAt` is null or in
   * the future. An admin's answer lists every key; this keeps only the caller's own. Null with no
   * signal or no answer.
   */
  async function readOwnKeys(): Promise<OwnKey[] | null> {
    if (stranger || !isOnline()) return null;
    const read = await api.call<{ yours?: unknown; apiKeyId?: unknown; revokedAt?: unknown; name?: unknown }[]>('/api/runners');
    if (read.kind !== 'ok' || !Array.isArray(read.body)) return null;
    const nowMs = now().getTime();
    return read.body.flatMap((one) => {
      if (one.yours !== true || typeof one.apiKeyId !== 'string' || typeof one.name !== 'string') return [];
      if (typeof one.revokedAt === 'string' && new Date(one.revokedAt).getTime() <= nowMs) return [];
      return [{ id: one.apiKeyId, name: one.name }];
    });
  }

  /** Lets a key in as the caller's agent on a list, in place of any key they let in before. Needs signal and is never queued. */
  const putAgent = (list: string, apiKeyId: string): Promise<CallOutcome> =>
    asked(() => api.send('PUT', `/api/lists/${encodeURIComponent(list)}/agent`, { apiKeyId }));

  /** Takes the caller's agent out of a list. Needs signal and is never queued. */
  const removeAgent = (list: string): Promise<CallOutcome> => asked(() => api.send('DELETE', `/api/lists/${encodeURIComponent(list)}/agent`));

  const findOnBoard = createFindTickets({ api, isOnline });

  /**
   * Tickets a todo could wait on, found by a key, a number or title words. Needs signal and is never queued:
   * with none it answers `no-signal`, and the sheet offers a whole key typed in instead.
   */
  const findTickets = async (query: string, options?: FindOptions): Promise<FindResult> => (stranger ? { kind: 'failed' } : findOnBoard(query, options));

  const workSession = createWorkSession({ api, db, isOnline, notify, stranger: () => stranger !== null, refuse: () => markRefused(true) });

  const reportFromHatch = createReadReport({ api, isOnline });

  /** One list's report for a period. Needs signal, is never queued and nothing of it is kept. */
  async function readReport(list: string, query: ReportQuery, written: Reader = 'person'): Promise<ReportResult> {
    if (stranger) return { kind: 'failed' };
    const result = await reportFromHatch(list, query, written);
    if (result.kind === 'signed-out') markRefused(true);
    return result;
  }

  const sessionsFromHatch = createReadSessions({ api, isOnline });

  /** The person's work sessions for some days. Needs signal, is never queued and nothing of it is kept. */
  async function readSessions(query: SessionsQuery): Promise<SessionsResult> {
    if (stranger) return { kind: 'failed' };
    const result = await sessionsFromHatch(query);
    if (result.kind === 'signed-out') markRefused(true);
    return result;
  }

  const monthTicketsFromHatch = createReadMonthTickets({ api, isOnline });

  /** The tickets a month's sessions name. Needs signal, is never queued and nothing of it is kept. */
  async function readMonthTickets(query: MonthTicketsQuery): Promise<MonthTicketsResult> {
    if (stranger) return { kind: 'failed' };
    const result = await monthTicketsFromHatch(query);
    if (result.kind === 'signed-out') markRefused(true);
    return result;
  }

  const roundingToHatch = createSetRounding({ api, isOnline });

  /** Sets the person's own rounding step. Needs signal, is never queued and nothing of it is kept. */
  async function setRounding(step: RoundingStep): Promise<WorkOutcome> {
    if (stranger) return { kind: 'failed' };
    const result = await roundingToHatch(step);
    if (result.kind === 'signed-out') markRefused(true);
    return result;
  }

  const pdfFromHatch = createDownloadReportPdf({ api, isOnline });

  /** The client's version of one list's report as a PDF. Needs signal, is never queued and nothing of it is kept. */
  async function downloadReportPdf(
    list: string, query: ReportQuery, periodKind: 'week' | 'month' | 'range', includeHours: boolean,
  ): Promise<FileResult> {
    if (stranger) return { kind: 'failed' };
    const result = await pdfFromHatch(list, query, periodKind, includeHours);
    if (result.kind === 'unauthorized') markRefused(true);
    return result;
  }

  const monthCsvFromHatch = createDownloadMonthCsv({ api, isOnline });

  /** One month of ended work sessions as a CSV. Needs signal, is never queued and nothing of it is kept. */
  async function downloadMonthCsv(month: string, offsetMinutes: number): Promise<FileResult> {
    if (stranger) return { kind: 'failed' };
    const result = await monthCsvFromHatch(month, offsetMinutes);
    if (result.kind === 'unauthorized') markRefused(true);
    return result;
  }

  /** Sends what waits, if it is right to, and notes where the sender ended up. */
  async function kickSend(afterSignal = false): Promise<boolean> {
    // The sender asks `allowed` itself, holding the lock, so a window that is not sending asks nothing.
    const went = await (afterSignal ? send.online() : send.kick());
    // The sender stops at a 401 and settles nothing; that stays set after its next run starts over.
    if (send.state().state === 'signed-out') markRefused(true);
    return went;
  }

  /**
   * What signing out now would leave behind, for the sheet to ask about before
   * it does. A sender waiting to retry is no signal, as the strip reads it:
   * asked to send first, it would only go on waiting.
   */
  async function leaving(): Promise<Leaving> {
    // A hand-off still inside its five seconds is waiting, and is counted as one.
    await flushHolds();
    const held = await (await db()).readHeld();
    const signal = isOnline() && status.failure !== 'no-signal' && send.state().state !== 'waiting';
    // An open stretch that would be queued if ended counts as one change waiting; nothing here ends it.
    const open = await (await db()).readMeta('stretch');
    const ranLong = open !== undefined && elapsed(open, now().getTime()) >= MIN_SECONDS;
    // A long stretch that already ended is waiting on an answer, the same way: never sent unanswered.
    const list = (await (await db()).readMeta('owed')) ?? [];
    return { waiting: held.changes.length + (ranLong ? 1 : 0) + list.length, aside: held.aside.length, signal };
  }

  /**
   * Kicks the sender and waits for it to settle what it can - but not forever:
   * a sender that falls to retrying is left to it, since "send what you can
   * first" has already been answered by then.
   */
  async function sendFirst(): Promise<{ waiting: number; aside: number }> {
    // The open stretch joins the queue first, so what is sent includes the time. One that ran long is owed
    // an answer instead, and is never sent: it still counts as waiting, below.
    if (!stranger) await endStretch();
    const kicked = send.kick();
    let finished = false;
    void kicked.then(
      () => (finished = true),
      () => (finished = true),
    );
    await pollUntil(() => finished || send.state().state === 'waiting' || send.state().state === 'signed-out');
    const held = await (await db()).readHeld();
    const list = (await (await db()).readMeta('owed')) ?? [];
    return { waiting: held.changes.length + list.length, aside: held.aside.length };
  }

  // The one call to Hatch for this device's sign-out, shared by whoever asks while it is in flight.
  let owedCall: Promise<boolean> | null = null;

  /**
   * Tells Hatch this device signed out, or joins the call already doing so.
   * True where Hatch answered, and the marker is then `done`; false where it
   * did not, and the marker stays `owed`.
   */
  function tellHatch(): Promise<boolean> {
    return (owedCall ??= api
      .signOut()
      .then((read) => {
        if (read) {
          writeMarker(deps.session, 'done');
          notify();
        }
        return read;
      })
      .finally(() => {
        owedCall = null;
      }));
  }

  /** Tells Hatch this device signed out, once, sharing the one call in flight with anybody else that asks. */
  async function settleOwed(): Promise<void> {
    if (readMarker(deps.session) !== 'owed') return;
    await tellHatch();
  }

  /**
   * Clears the phone and signs out of Hatch. The clear runs whether Hatch can
   * be told or not, so a lost phone with no signal is still emptied; telling
   * Hatch is then `settleOwed`'s job, tried again on every look until it
   * answers.
   */
  async function signOut(): Promise<'signed-out' | 'owed'> {
    // A hand-off still inside its five seconds is queued first, so clearing the phone does not lose it unsent.
    await flushHolds().catch(() => undefined);
    // The open stretch ends first: the marker shuts `db()`, and a failing database must not stop a sign-out.
    try {
      await endStretch();
    } catch {
      // Nothing more can be done for the time; the sign-out goes on.
    }
    // The marker goes first: it shuts `db()` before anything already running
    // gets its turn, so nothing reopens the database while it is being cleared.
    writeMarker(deps.session, 'owed');
    // What the phone holds of the session is in the database cleared below; the card is only in memory. Hatch is not told.
    workSession.forget();
    notify();
    // The call starts here, or is already started by whoever the notice woke,
    // and is joined at the end: asking again then could find it already over.
    const told = tellHatch();
    send.halt();
    if (opening) {
      try {
        (await opening).close();
      } catch {
        // Already failing to open; there is nothing open to close.
      }
      opening = null;
    }
    try {
      await clearPeckDatabase(deps.indexedDB);
    } catch {
      // Nothing more can be done about a database that will not delete.
    }
    otherWindows()?.postMessage('signed-out');

    return (await told) ? 'signed-out' : 'owed';
  }

  /** Asks the browser once to keep Peck's storage, and remembers what it said. */
  async function askToPersist() {
    const storage = deps.storage;
    if (typeof storage?.persist !== 'function') return;
    try {
      const keep = await db();
      if ((await keep.readMeta('persist')) !== undefined) return;
      await keep.writeMeta('persist', { granted: await storage.persist(), at: now().getTime() });
    } catch {
      // Not being kept is no reason to fail a refresh that worked; the next one asks again.
    }
  }

  async function refresh(): Promise<Failure | null> {
    // Nothing refreshes for a phone Hatch refused, or one that holds another person's lists.
    if (stranger) return status.failure;
    if (refused) return 'signed-out';
    const outcome = await refreshOnce();
    status = { lastTried: now().getTime(), failure: outcome.kind === 'failed' ? outcome.reason : null };
    if (outcome.kind === 'failed' && outcome.reason === 'signed-out') markRefused(true);
    if (outcome.kind === 'committed') {
      await askToPersist();
      // A refresh that took the clock off ends a stretch left open, as turning it off does.
      if (!(await clockOn().catch(() => true))) await endStretch().catch(() => {});
    }
    notify();
    return status.failure;
  }

  /** Clears another person's lists off this phone, for the one who signed in to carry on. False where the database would not go. */
  async function clearForNewPerson(): Promise<boolean> {
    send.halt();
    if (opening) {
      try {
        (await opening).close();
      } catch {
        // Already failing to open; there is nothing open to close.
      }
      opening = null;
    }
    workSession.forget();
    try {
      await clearPeckDatabase(deps.indexedDB);
    } catch {
      return false;
    }
    otherWindows()?.postMessage('changed');
    return true;
  }

  /**
   * Signs this device out of Hatch and nothing more, so the person whose lists
   * these are can sign in. The phone's contents stay, and no marker is written:
   * they are that person's, and waiting for them.
   */
  const signOutForOwner = (): Promise<boolean> => api.signOut();

  /**
   * Looks now, and again when Peck comes back to the front, signal returns,
   * and every minute while in front. Each of those also kicks the sender
   * first, falling back to a plain refresh only where it did not go.
   *
   * With a marker present, none of that runs: the owed call is made instead,
   * where the marker is `owed`, and nothing else.
   */
  function start(page: KeepPage): () => void {
    otherWindows();
    const go = async (afterSignal: boolean) => {
      if (await kickSend(afterSignal)) return;
      // The sender stopped at a refusal or at another person: nothing refreshes either.
      if (refused || stranger) return;
      if (await allowed()) await refresh();
    };
    const look = () => {
      if (readMarker(deps.session) !== 'none') {
        void settleOwed();
        return;
      }
      void go(false);
    };
    const online = () => {
      if (readMarker(deps.session) !== 'none') {
        void settleOwed();
        return;
      }
      // Whoever is signed in may have changed while there was no signal.
      verified = false;
      void go(true);
    };
    const seen = () => {
      if (page.document.visibilityState === 'visible') look();
    };
    const leave = () => void flushHolds();
    // Coming to the front is when another window of this browser may have signed in as somebody else.
    const front = () => {
      // Best effort: the browser may stop before the save finishes.
      if (page.document.visibilityState === 'hidden') void flushHolds();
      if (page.document.visibilityState === 'visible') verified = false;
      seen();
    };

    look();
    page.document.addEventListener('visibilitychange', front);
    page.addEventListener('online', online);
    page.addEventListener('pagehide', leave);
    const timer = setInterval(seen, REFRESH_EVERY_MS);

    return () => {
      clearInterval(timer);
      page.document.removeEventListener('visibilitychange', front);
      page.removeEventListener('online', online);
      page.removeEventListener('pagehide', leave);
    };
  }

  return {
    /** Hatch's last answer alone, with nothing that waits laid over it. A screen reads `shownLists`. */
    readLists: async (): Promise<KeptList[]> => (await db()).readLists(),
    /** Hatch's last answer for one list, alone. A screen reads `shownList`. */
    readList: async (key: string): Promise<KeptList | undefined> => (await db()).readList(key),
    /** Every list as a screen shows it. */
    shownLists,
    shownList,
    /**
     * Whose database this is, once a first refresh has written it; undefined
     * before. A row's "{name} has it" compares an assignee's name against this
     * one's, by name rather than id: the phone holds no person id of its own
     * for `readMe` to compare, only this owner row. Two members sharing a name
     * would read as the same person; nothing here tells them apart.
     */
    owner: async (): Promise<Owner | undefined> => (stranger ? undefined : (await db()).readMeta('owner')),
    /**
     * The key of the list this phone opened last, or undefined where none has been. It lives in the
     * phone's database with the rest of the copy, so signing out clears it. A stranger has none.
     */
    lastList: async (): Promise<string | undefined> => (stranger ? undefined : (await db()).readMeta('lastList')),
    /**
     * The board projects the person may file into, as of the last refresh that read them: key and name, in the
     * order Hatch gave them. Undefined before a refresh has, and for a stranger. It lives in the phone's database
     * with the rest of the copy, so signing out clears it.
     */
    projects: async (): Promise<KeptProject[] | undefined> => (stranger ? undefined : (await db()).readMeta('projects')),
    /** Remembers the list now open, for `/peck/` to open next time. Does nothing for a stranger. */
    setLastList: async (key: string): Promise<void> => {
      if (stranger) return;
      await (await db()).writeMeta('lastList', key);
    },
    change,
    stretch,
    openStretch,
    /** Whether the person keeps a clock; true where the phone holds no value. */
    clockOn,
    setClock,
    pauseStretch,
    endStretch,
    touchStretch,
    /** The stretches owed an answer, oldest first. */
    owed,
    answerOwed,
    meeting,
    /** The work session running, as the phone holds it; null where none, and for a stranger. */
    workSession: workSession.running,
    /** The session that just ended, until Done; null where none. */
    workSessionCard: workSession.card,
    clockIn: workSession.clockIn,
    clockOut: workSession.clockOut,
    moveWorkStart: workSession.moveStart,
    moveWorkEnd: workSession.moveEnd,
    /** One session with its notes, read from Hatch: it needs signal. */
    readSession: workSession.readSession,
    /** Changes a session's start, end or purpose, or deletes it. Needs signal, never queued. */
    saveSession: workSession.saveSession,
    deleteSession: workSession.deleteSession,
    /** Adds a note to a session at a time given, changes a note, or deletes it. Needs signal, never queued. */
    addSession: workSession.addSession,
    addNoteAt: workSession.addNoteAt,
    changeNote: workSession.changeNote,
    deleteNote: workSession.deleteNote,
    doneWithSession: workSession.done,
    /** The notes of the session running, read from Hatch: they need signal. */
    workNotes: workSession.notes,
    /** Saves a note on the session running; never queued. */
    addNote: workSession.addNote,
    uploadAttachment: workSession.uploadAttachment,
    /** The note typed and not saved for the session running. */
    noteDraft: workSession.draft,
    setNoteDraft: workSession.setDraft,
    startMeeting,
    endMeeting,
    chooseAsker,
    addPerson,
    makeInMeeting,
    countInMeeting,
    makeList,
    addMember,
    removeMember,
    readPeople,
    readOwnKeys,
    putAgent,
    removeAgent,
    findTickets,
    readReport,
    readSessions,
    readMonthTickets,
    setRounding,
    downloadReportPdf,
    downloadMonthCsv,
    /** The changes waiting to be sent, in the order made. */
    readChanges,
    /** The changes Hatch held back or refused, for the person to choose over. */
    readAside,
    /** What waits for one todo, named by its key or, for one made here, its id. */
    waitingOn: async (todo: string): Promise<Waiting> => waitingFor(todo, await readChanges()),
    /** How many changes wait, in every list. */
    waitingCount: async (): Promise<number> => (await readChanges()).length,
    status: (): Status => status,
    refresh,
    /** What the sender is doing now: idle, sending, waiting to retry, or signed out; and each todo it is moving. */
    sendState: send.state,
    /** Moves on every commit, every status change and every change made, here or in another window; the snapshot of `useSyncExternalStore`. */
    version: (): number => version,
    subscribe(listener: () => void): () => void {
      otherWindows();
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
    /** `none`, `owed` or `done`: whether this phone has signed out, and whether Hatch has been told. */
    marker: (): Marker => readMarker(deps.session),
    /** Clears the marker: this browser is signed in again, on this phone or another. */
    clearMarker: (): void => {
      clearSessionMarker(deps.session);
      notify();
    },
    /**
     * The person chose a side of one field of a clash. It is held for five
     * seconds, to be undone, and then queued as a `pick`.
     */
    decide: (asideId: string, field: Decision['field'], keepSide: Decision['keep']): void => pickTimer.decide({ asideId, field, keep: keepSide }),
    /** Takes back the choice still inside its five seconds. */
    undoDecision: (): void => pickTimer.cancel(),
    /** Lets a choice go uncommitted, as closing the sheet does: the question is asked again. */
    forgetDecision: (): void => pickTimer.cancel(),
    /** The choice inside its five seconds, or null; the snapshot of `useSyncExternalStore`. */
    decided: (): Decision | null => pickTimer.current(),
    subscribeDecision: (listener: () => void): (() => void) => pickTimer.subscribe(listener),
    /** Hands a todo to a person, held for five seconds to undo. Anything held before is queued at once. */
    handoff,
    /** Says a draft was sent, held for five seconds to undo. Sends nothing: it is only what the person said. */
    sent,
    /** Sends a refused change again, as it was made. */
    resendAside: (id: string): Promise<void> => resolveAside((held) => resend(held, id), true),
    /** Lets a refused change go. */
    discardAside: (id: string): Promise<void> => resolveAside((held) => discard(held, id), false),
    /** Whether Hatch refused a call and has not named anybody since: the queue and copy wait for a sign-in. */
    signedOut: (): boolean => refused || send.state().state === 'signed-out',
    /** Set where the person signed in is not the one this phone's lists belong to; null otherwise. */
    stranger: (): Stranger | null => stranger,
    clearForNewPerson,
    signOutForOwner,
    leaving,
    sendFirst,
    signOut,
    settleOwed,
    start,
  };
}

export type Keep = ReturnType<typeof createKeep>;

/** Checks `predicate` once a macrotask, so a real wait or a real fetch gets to run between checks. */
function pollUntil(predicate: () => boolean): Promise<void> {
  return new Promise((resolve) => {
    const check = () => {
      if (predicate()) {
        resolve();
        return;
      }
      setTimeout(check, 0);
    };
    check();
  });
}
