/* What the split dialog holds, and every request it makes, as a plain object.

   The web test run has no DOM, so a hook's state cannot be tested; this is the
   same split `readTrains` makes in lib/useTrains.ts. The session takes its
   reads as arguments and tells `onChange` after every change; lib/useSplit.ts
   only binds it to React.

   The page asks the server for the plan on every tick, and the server decides
   everything in it. The rules kept here are about asking well:

   - The first read may use the key the dialog was opened on. The server counts
     a key below the epic as blocked, so every later read and the press go to
     the epic's own key, or unticking that ticket would do nothing.
   - Reads are numbered and only the newest answer or error applies. The last
     plan stays drawn while the next is read.
   - The press is the only call that writes. Closing sends nothing. */

import { createLedger } from './refresh';
import { HttpError, message } from './errors';
import { oldestOpenQuestion, pressOff, readParams, splitRequest, ticksSignature, toggled } from './split';
import type { PressOff, SplitQuestion, Ticks } from './split';
import type { Issue, Question, SplitPlan, SplitPlanParams, SplitRequest, SplitResult } from '../types';

/** The calls the session makes, passed in so a test can answer them. */
export interface SplitReads {
  getSplitPlan: (key: string, params: SplitPlanParams) => Promise<SplitPlan>;
  getIssueQuestions: (key: string) => Promise<Question[]>;
  postSplit: (key: string, request: SplitRequest) => Promise<SplitResult>;
  putSplitRequest: (key: string, request: { questionId: number } | { words: string }) => Promise<Issue>;
}

/** What a caller may hand the dialog: the ticket it was opened on, and a question to start from. */
export interface SplitAsk {
  key: string;
  question?: SplitQuestion;
  /** The ticket is already marked for a session to split, so that press is not offered again. */
  marked?: boolean;
}

/** Everything the dialog draws. A new object after every change. */
export interface SplitView {
  open: boolean;
  /** The key the dialog was opened on. */
  opened: string | null;
  /** The opened ticket has nothing under it, so a session may be asked to split it. */
  leaf: boolean;
  /** It has nothing under it and is under no ticket: the dialog asks which of two presses. */
  choice: boolean;
  /** It is already marked to be split. */
  marked: boolean;
  /** The epic being split, once the first read has said which. */
  epic: string | null;
  /** The first reads are not done: no lists are drawn yet. */
  opening: boolean;
  /** The newest plan, kept drawn while the next is read. */
  plan: SplitPlan | null;
  /** A read is on its way. */
  reading: boolean;
  ticks: Ticks;
  /** What each unticked follower waited on, so it draws ticked again once what it followed does. */
  followed: ReadonlyMap<string, string>;
  /** The reason each stuck ticket is stuck, by key. */
  why: ReadonlyMap<string, string>;
  /** What the question field says. */
  words: string;
  /** The title as typed, or null where it follows the plan. */
  title: string | null;
  /** The day to look again, as `yyyy-MM-dd`; empty where none is chosen, and when the dialog is closed. */
  day: string;
  /** The tickets elsewhere that should not wait on the new epic. */
  notWaiting: ReadonlySet<string>;
  /** The server's sentence about a plan that went stale, shown above the lists. */
  notice: string | null;
  /** The sentence for anything else that went wrong. */
  error: string | null;
  /** The press is on its way. */
  busy: boolean;
  /** Why the press is off, or null where it is on. */
  off: PressOff | null;
}

export interface SplitSession {
  view: () => SplitView;
  /** Opens the dialog on a ticket, and reads. */
  ask: (ask: SplitAsk | null) => void;
  /** Ticks or unticks one ticket, and reads again. */
  toggle: (key: string) => void;
  setWords: (words: string) => void;
  setTitle: (title: string) => void;
  /** Chooses the day to look at the parked half again; empty takes it back. */
  setDay: (day: string) => void;
  /** Ticks or unticks a ticket that waits on the epic itself. */
  toggleNotWaiting: (key: string) => void;
  /** Splits the ticket, or parks it whole. */
  confirm: () => void;
  /** Marks the opened ticket for a session to split, at the question or the words in the field. */
  askSession: () => void;
  /** Leaves everything as it is: nothing is sent. */
  close: () => void;
  /** Swaps in the latest `reload` and `onSplit`, which a page that renders again hands over. */
  handle: (handlers: SplitHandlers) => void;
}

export interface SplitHandlers {
  /** How the page catches up with what the split did. */
  reload: () => Promise<void>;
  /** Told once the split went through and the page has read again. */
  onSplit?: (result: SplitResult) => void;
  /** Told once the ticket is marked for a session and the page has read again. */
  onAsked?: (issue: Issue) => void;
}

interface State {
  open: boolean;
  opened: string | null;
  leaf: boolean;
  marked: boolean;
  epic: string | null;
  opening: boolean;
  plan: SplitPlan | null;
  /** The ticks the plan on screen was read for. */
  readFor: string | null;
  reading: boolean;
  ticks: Ticks;
  /** What each unticked follower waited on, so ticking it back does not move it alone. */
  followed: ReadonlyMap<string, string>;
  why: ReadonlyMap<string, string>;
  words: string;
  /** Whether the words are the person's or the caller's own, rather than one
      found by a tick's own read: those alone are never replaced. */
  own: boolean;
  question: SplitQuestion | null;
  title: string | null;
  day: string;
  notWaiting: ReadonlySet<string>;
  notice: string | null;
  error: string | null;
  busy: boolean;
}

const none: Ticks = { blocked: new Set(), off: new Set() };

const closed: State = {
  open: false,
  opened: null,
  leaf: false,
  marked: false,
  epic: null,
  opening: false,
  plan: null,
  readFor: null,
  reading: false,
  ticks: none,
  followed: new Map(),
  why: new Map(),
  words: '',
  own: false,
  question: null,
  title: null,
  day: '',
  notWaiting: new Set(),
  notice: null,
  error: null,
  busy: false,
};

const bare: SplitPlanParams = { blocked: [], stays: [] };

/** What `notWaiting` keeps of itself once the plan says who still waits on the epic. */
const stillListed = (kept: ReadonlySet<string>, plan: SplitPlan): ReadonlySet<string> =>
  new Set(plan.waitOnEpic.filter((w) => kept.has(w.key)).map((w) => w.key));

export function createSplitSession({
  reads,
  onChange,
  reload,
  onSplit,
  onAsked,
}: { reads: SplitReads; onChange: () => void } & SplitHandlers): SplitSession {
  const ledger = createLedger();
  let handlers: SplitHandlers = { reload, onSplit, onAsked };
  let state: State = closed;
  let snapshot: SplitView | null = null;
  /** Moving tickets already asked with no open question, so a tick does not
      ask every one of them again on every read. Cleared by `ask`. */
  let noQuestion = new Set<string>();

  const set = (next: Partial<State>) => {
    state = { ...state, ...next };
    snapshot = null;
    onChange();
  };

  const view = (): SplitView => {
    if (snapshot) return snapshot;
    const current = state.plan !== null && state.readFor === ticksSignature(state.ticks);
    snapshot = {
      open: state.open,
      opened: state.opened,
      leaf: state.leaf,
      choice: state.leaf && state.plan !== null && state.plan.key === state.opened,
      marked: state.marked,
      epic: state.epic,
      opening: state.opening,
      plan: state.plan,
      reading: state.reading,
      ticks: state.ticks,
      followed: state.followed,
      why: state.why,
      words: state.words,
      title: state.title,
      day: state.day,
      notWaiting: state.notWaiting,
      notice: state.notice,
      error: state.error,
      busy: state.busy,
      off: state.open
        ? pressOff({
            plan: state.plan,
            current,
            busy: state.busy,
            titleBlank: state.title !== null && state.title.trim() === '',
            question: state.words,
            day: state.day,
          })
        : null,
    };
    return snapshot;
  };

  /**
   * The oldest open question on the first moving ticket that has one, asked of
   * each in board order until one does. A card cannot say: the search read that
   * draws one leaves its question count at none, as no list but the board's
   * counts them.
   */
  const findQuestion = async (plan: SplitPlan): Promise<SplitQuestion | null> => {
    for (const ticket of plan.moves) {
      if (noQuestion.has(ticket.key)) continue;
      try {
        const found = oldestOpenQuestion(await reads.getIssueQuestions(ticket.key));
        if (found) return { id: found.id, issueKey: found.issueKey, body: found.body };
        noQuestion.add(ticket.key);
      } catch {
        // A question that cannot be read is one to type.
      }
    }
    return null;
  };

  /** The oldest open question on one ticket, or null where it has none or cannot be read. */
  const questionOn = async (key: string): Promise<SplitQuestion | null> => {
    try {
      const found = oldestOpenQuestion(await reads.getIssueQuestions(key));
      return found ? { id: found.id, issueKey: found.issueKey, body: found.body } : null;
    } catch {
      return null;
    }
  };

  const open = async (ask: SplitAsk, ticket: number) => {
    try {
      let plan = await reads.getSplitPlan(ask.key, bare);
      if (!ledger.isCurrent(ticket)) return;

      // A refusal with no epic to read again: stop where it is said.
      if (plan.key === null) {
        set({ opening: false, plan, readFor: ticksSignature(none) });
        return;
      }

      const epic = plan.key;
      // The first read is for the opened ticket, so only it says whether that one has anything under it.
      const leaf = plan.criteria != null;
      // Named at once, so the heading is never about the ticket it was opened
      // on: the lists still wait on `plan`, which stays null until the read
      // below lands.
      set({ epic });

      let stuck = plan.stuck;
      let ticks: Ticks;
      if (epic !== ask.key) {
        // Opened below the epic: that ticket is the one blocked, and the read
        // above was already made for it. `stuck` is only listed where nothing
        // is named, so the epic is read bare for it.
        ticks = { blocked: new Set([ask.key]), off: new Set() };
        stuck = (await reads.getSplitPlan(epic, bare)).stuck;
        if (!ledger.isCurrent(ticket)) return;
      } else {
        ticks = { blocked: new Set(stuck.map((s) => s.key)), off: new Set() };
        if (stuck.length > 0) {
          plan = await reads.getSplitPlan(epic, readParams(ticks));
          if (!ledger.isCurrent(ticket)) return;
        }
      }

      // Under no ticket and with nothing under it, nothing moves, so the question is the ticket's own.
      const question = ask.question ?? (leaf && epic === ask.key ? await questionOn(ask.key) : await findQuestion(plan));
      if (!ledger.isCurrent(ticket)) return;

      set({
        opening: false,
        leaf,
        epic,
        plan,
        ticks,
        readFor: ticksSignature(ticks),
        why: new Map(stuck.map((s) => [s.key, s.why])),
        question,
        words: question?.body ?? '',
        own: ask.question !== undefined,
      });
    } catch (err) {
      if (ledger.isCurrent(ticket)) set({ opening: false, error: message(err) });
    }
  };

  /**
   * Reads the plan for the ticks held now. A `400` means a ticket that was
   * named has closed or moved: its sentence is shown, the epic is read bare,
   * the names it no longer keeps are dropped, and the plan is read once more.
   */
  const read = async (keepNotice = false) => {
    const epic = state.epic;
    if (epic === null) return;
    const ticket = ledger.begin();
    const asked = state.ticks;
    set({ reading: true, error: null, notice: keepNotice ? state.notice : null });

    /* Both paths below go through here, so plan and words land together: the
       press stays off for `reading` until this returns, even where it has to
       look for a question first. */
    const apply = async (plan: SplitPlan, ticks: Ticks, notice: string | null) => {
      const base = {
        plan,
        ticks,
        readFor: ticksSignature(ticks),
        reading: false,
        notice,
        notWaiting: stillListed(state.notWaiting, plan),
      };

      const held = state.question;
      const stale = held === null || (held.issueKey !== plan.key && !plan.moves.some((t) => t.key === held.issueKey));
      if (!state.own && !plan.refusal && stale) {
        const found = await findQuestion(plan);
        if (!ledger.isCurrent(ticket)) return;
        if (found && !state.own) {
          set({ ...base, question: found, words: found.body });
          return;
        }
      }
      set(base);
    };

    try {
      const plan = await reads.getSplitPlan(epic, readParams(asked));
      if (!ledger.isCurrent(ticket)) return;
      await apply(plan, asked, keepNotice ? state.notice : null);
    } catch (err) {
      if (!ledger.isCurrent(ticket)) return;
      if (!(err instanceof HttpError) || err.status !== 400) {
        set({ reading: false, error: message(err) });
        return;
      }

      const why = message(err);
      try {
        const fresh = await reads.getSplitPlan(epic, bare);
        if (!ledger.isCurrent(ticket)) return;
        const kept = new Set(fresh.stays.map((t) => t.key));
        const ticks: Ticks = {
          blocked: new Set([...asked.blocked].filter((k) => kept.has(k))),
          off: new Set([...asked.off].filter((k) => kept.has(k))),
        };
        const plan = await reads.getSplitPlan(epic, readParams(ticks));
        if (!ledger.isCurrent(ticket)) return;
        set({ why: new Map(fresh.stuck.map((s) => [s.key, s.why])) });
        await apply(plan, ticks, why);
      } catch (again) {
        if (ledger.isCurrent(ticket)) set({ reading: false, error: message(again) });
      }
    }
  };

  return {
    view,

    ask: (ask) => {
      noQuestion = new Set();
      const ticket = ledger.begin();
      if (!ask) {
        state = closed;
        snapshot = null;
        onChange();
        return;
      }
      state = { ...closed, open: true, opened: ask.key, marked: ask.marked ?? false, opening: true };
      snapshot = null;
      onChange();
      void open(ask, ticket);
    },

    toggle: (key) => {
      if (!state.plan || state.busy || state.epic === null) return;
      const next = toggled(state.ticks, key, state.plan, state.followed);
      set({ ticks: next.ticks, followed: next.followed });
      void read();
    },

    setWords: (words) => set({ words, own: true }),
    setTitle: (title) => set({ title }),
    setDay: (day) => set({ day }),

    toggleNotWaiting: (key) => {
      const next = new Set(state.notWaiting);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      set({ notWaiting: next });
    },

    confirm: () => {
      const plan = state.plan;
      const epic = state.epic;
      if (!plan || epic === null || view().off !== null) return;

      const request = splitRequest({
        plan,
        ticks: state.ticks,
        words: state.words,
        question: state.question,
        title: state.title,
        notWaiting: state.notWaiting,
        day: state.day,
      });
      const ticket = ledger.begin();
      set({ busy: true, error: null, notice: null });

      void (async () => {
        try {
          const result = await reads.postSplit(epic, request);
          // The split is made: the page catches up and the corner is raised
          // whether or not the dialog is still the one open, as leaving it
          // during the press sends nothing but does not stop the request.
          try {
            await handlers.reload();
          } catch {
            // The split is made; the page reports its own failure to read.
          }
          handlers.onSplit?.(result);
          // Close only a dialog that is still this one: left, or opened again
          // meanwhile, is not touched.
          if (ledger.isCurrent(ticket)) {
            ledger.invalidate();
            state = closed;
            snapshot = null;
            onChange();
          }
        } catch (err) {
          if (!ledger.isCurrent(ticket)) return;
          if (err instanceof HttpError && err.status === 409) {
            // The plan went stale, or was refused: say so, and read it again
            // where it stands. Nothing the person typed is touched.
            set({ busy: false, notice: message(err) });
            void read(true);
          } else {
            set({ busy: false, error: message(err) });
          }
        }
      })();
    },

    askSession: () => {
      const { opened, plan, question, words } = state;
      // Not while a plan is on its way: the read may yet change the words in the field.
      if (!plan || opened === null || !state.leaf || state.marked || state.busy || state.reading || words.trim() === '') return;

      // A question on the ticket that was left as it was is named; anything else goes as words.
      const request =
        question !== null && question.issueKey === opened && words === question.body
          ? { questionId: question.id }
          : { words: words.trim() };
      const ticket = ledger.begin();
      set({ busy: true, error: null, notice: null });

      void (async () => {
        try {
          const issue = await reads.putSplitRequest(opened, request);
          try {
            await handlers.reload();
          } catch {
            // The ticket is marked; the page reports its own failure to read.
          }
          handlers.onAsked?.(issue);
          if (ledger.isCurrent(ticket)) {
            ledger.invalidate();
            state = closed;
            snapshot = null;
            onChange();
          }
        } catch (err) {
          if (ledger.isCurrent(ticket)) set({ busy: false, error: message(err) });
        }
      })();
    },

    handle: (next) => {
      handlers = next;
    },

    close: () => {
      ledger.invalidate();
      state = closed;
      snapshot = null;
      onChange();
    },
  };
}
