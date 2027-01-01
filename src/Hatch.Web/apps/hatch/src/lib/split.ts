/* What the split dialog says, and what it asks for.

   Splitting an epic at its blocker moves the stuck tickets, and whatever waits
   on them, under a new epic that is parked. The server works out every part of
   that (`GET /api/issues/{key}/split`), so this module only decides how the
   plan is worded, which side each ticket is drawn on, what the press sends and
   when it is off.

   It is a module rather than a block in the dialog for the reason
   lib/remand.ts gives: there is no DOM in the web test run, and getting a
   request slightly wrong has no visible symptom. Nothing here judges a plan.
   Where the server refuses a cut, it says why, and the sentence is shown as it
   came. */

import { todayUtc } from './parkedWords';
import type { SplitCut, SplitPlan, SplitRequest, SplitResult, SplitTicket, Status } from '../types';

/**
 * Whether Split is offered on a ticket: it is open, and it has nothing under
 * it, or it is an epic, or the board calls it stuck under one. `stuck` is the
 * single issue read's sentence; the page does not work it out.
 */
export const canSplit = (
  type: string,
  status: Status | undefined,
  stuck: string | null | undefined,
  hasChildren: boolean,
): boolean =>
  status !== undefined && !status.isTerminal && !status.isDeferred && (type === 'epic' || !!stuck || !hasChildren);

/** The dialog's heading. It is about the epic, wherever the dialog was
    opened, and never the ticket it was opened on: `null` while the first
    read has not yet said which epic that is. */
export const splitHeading = (key: string | null): string => (key === null ? 'Split at its blocker' : `Split ${key} at its blocker`);

/** The press: `Park it whole` where nothing would stay to split off from. */
export const splitPressWord = (plan: SplitPlan | null): string => (plan?.whole ? 'Park it whole' : 'Split and park');

/** The one sentence that stands where the lists would be, for a plan with nothing done and nothing staying. */
export const wholeSentence = (key: string): string =>
  `Nothing under ${key} is done and nothing would stay, so there is nothing to split off. ${key} itself is parked.`;

/** One row of a side: a ticket, or a story cut in two that heads its own tickets. */
export type SplitRow =
  | { kind: 'ticket'; ticket: SplitTicket; under: string | null }
  | { kind: 'cut'; cut: SplitCut };

export interface SplitSides {
  /** What moves, in board order. */
  goes: SplitRow[];
  /** What stays, in board order. */
  stays: SplitRow[];
}

/**
 * The two sides of the dialog. A story in `cuts` is in neither `moves` nor
 * `stays`, so it is drawn as a heading, once on each side, ahead of the first
 * of its children that sits there. A cut story whose children there are cut
 * stories themselves has no ticket to go ahead of, and is put last.
 */
export function splitSides(plan: SplitPlan): SplitSides {
  const side = (tickets: SplitTicket[], listed: (cut: SplitCut) => string[]): SplitRow[] => {
    const rows: SplitRow[] = [];
    const headed = new Set<string>();
    const cutOf = new Map(plan.cuts.map((c) => [c.key, c]));

    for (const ticket of tickets) {
      const cut = ticket.parentKey ? cutOf.get(ticket.parentKey) : undefined;
      if (cut && !headed.has(cut.key)) {
        headed.add(cut.key);
        rows.push({ kind: 'cut', cut });
      }
      rows.push({ kind: 'ticket', ticket, under: cut ? cut.key : null });
    }
    for (const cut of plan.cuts) {
      if (!headed.has(cut.key) && listed(cut).length > 0) rows.push({ kind: 'cut', cut });
    }
    return rows;
  };

  return { goes: side(plan.moves, (c) => c.goes), stays: side(plan.stays, (c) => c.stays) };
}

/** What a person has ticked, as two sets: what they asked to move, and what they took back. */
export interface Ticks {
  blocked: ReadonlySet<string>;
  off: ReadonlySet<string>;
}

/** What the plan is read for: the blocked tickets less the unticked ones, and the unticked ones as staying. */
export function readParams(ticks: Ticks): { blocked: string[]; stays: string[] } {
  return {
    blocked: [...ticks.blocked].filter((k) => !ticks.off.has(k)),
    stays: [...ticks.off],
  };
}

/** The ticks as one string, so a plan can say which ticks it was read for. */
export function ticksSignature(ticks: Ticks): string {
  const { blocked, stays } = readParams(ticks);
  return JSON.stringify([[...blocked].sort(), [...stays].sort()]);
}

/**
 * Whether a ticket is drawn ticked: it moves in the plan on screen, or it was
 * just ticked, or it follows a ticket that is ticked - and in none of these
 * once unticked. A follower is remembered by what it followed, since a refused
 * plan leaves it out and the tick would otherwise show off until the next read.
 */
export function isTicked(
  key: string,
  plan: SplitPlan,
  ticks: Ticks,
  followed: ReadonlyMap<string, string> = new Map(),
): boolean {
  if (ticks.off.has(key)) return false;
  if (ticks.blocked.has(key) || plan.moves.some((t) => t.key === key)) return true;
  const follows = followed.get(key);
  return follows !== undefined && isTicked(follows, plan, ticks);
}

/**
 * Whether a row has a tick at all: every open one does, so an epic with
 * nothing stuck can still be split. A story cut in two is shown for what it
 * means and has none, and neither has a ticket in a deferred column.
 */
export const hasTick = (ticket: SplitTicket, deferred: ReadonlySet<string>): boolean => !deferred.has(ticket.status);

/** The ticks after one is pressed. */
export function toggled(
  ticks: Ticks,
  key: string,
  plan: SplitPlan,
  followed: ReadonlyMap<string, string>,
): { ticks: Ticks; followed: ReadonlyMap<string, string> } {
  const blocked = new Set(ticks.blocked);
  const off = new Set(ticks.off);
  const nextFollowed = new Map(followed);

  if (isTicked(key, plan, ticks, followed)) {
    // Unticked: always sent as staying. A follower is remembered with what it
    // followed, so ticking it back is not taken for a wish to move it alone.
    off.add(key);
    const row = plan.moves.find((t) => t.key === key);
    if (row?.waitsOn) nextFollowed.set(key, row.waitsOn);
  } else {
    off.delete(key);
    const follows = nextFollowed.get(key);
    const stillMoves = follows !== undefined && isTicked(follows, plan, { blocked, off }, followed);
    if (!stillMoves) blocked.add(key);
  }
  return { ticks: { blocked, off }, followed: nextFollowed };
}

/** Why the press is off, or null where it is on. */
export type PressOff = 'reading' | 'busy' | 'refused' | 'day' | 'dayNeedsQuestion' | 'title' | 'tick' | 'question';

export interface PressInput {
  plan: SplitPlan | null;
  /** Whether the plan on screen was read for the ticks on screen. */
  current: boolean;
  busy: boolean;
  /** Whether the title was typed, and is blank. */
  titleBlank: boolean;
  /** The words in the question field. */
  question: string;
  /** The day to look again, as `yyyy-MM-dd`, or empty where none was chosen. */
  day: string;
}

/**
 * When the press is off: no plan yet for the ticks shown, a refusal, a press
 * already on its way, a day before today, a day with nothing to wait for, a
 * title typed blank; and unless the epic is parked whole, nothing ticked to
 * move, or no question.
 *
 * A day is read only where a question is waited for, so an epic parked whole
 * with a day needs its question: without the day that question is optional.
 */
export function pressOff({ plan, current, busy, titleBlank, question, day }: PressInput): PressOff | null {
  if (!plan || !current) return 'reading';
  if (busy) return 'busy';
  if (plan.refusal) return 'refused';
  if (day !== '' && day < todayUtc()) return 'day';
  if (day !== '' && plan.whole && question.trim() === '') return 'dayNeedsQuestion';
  if (!plan.whole && titleBlank) return 'title';
  if (plan.whole) return null;
  if (plan.moves.length === 0) return 'tick';
  if (question.trim() === '') return 'question';
  return null;
}

/** The sentence that says why a press is off, for the reasons a person can do something about. */
export function pressOffSentence(why: PressOff | null): string | null {
  if (why === 'tick') return 'Tick a ticket to move.';
  if (why === 'question') return 'Say what it is waiting for.';
  if (why === 'title') return 'Give the new epic a title.';
  if (why === 'day') return 'Pick today or a later day.';
  if (why === 'dayNeedsQuestion') return 'A day to look again needs what it is waiting for.';
  return null;
}

/** An open question the new ticket could wait for, as the dialog holds it. */
export interface SplitQuestion {
  id: number;
  issueKey: string;
  body: string;
}

export interface RequestInput {
  plan: SplitPlan;
  ticks: Ticks;
  /** What the question field says. */
  words: string;
  /** The open question the field was filled from, if any. */
  question: SplitQuestion | null;
  /** The title as typed, or null where it was not. */
  title: string | null;
  /** The tickets elsewhere that should not wait on the new epic. */
  notWaiting: ReadonlySet<string>;
  /** The day to look again, as `yyyy-MM-dd`, or empty where none was chosen. */
  day: string;
}

/**
 * What `POST /api/issues/{key}/split` is sent. A question the person left as
 * it was, on the epic or a ticket that still moves, is named; words changed,
 * or whose ticket no longer moves, go as a new question. Never both. The title
 * is sent only where it was typed, and the day only where one was chosen.
 */
export function splitRequest({ plan, ticks, words, question, title, notWaiting, day }: RequestInput): SplitRequest {
  const { blocked, stays } = readParams(ticks);
  const request: SplitRequest = {
    blocked,
    stays,
    stamp: plan.stamp,
    notWaiting: plan.waitOnEpic.filter((w) => notWaiting.has(w.key)).map((w) => w.key),
    whole: plan.whole,
  };

  const kept =
    question !== null &&
    words === question.body &&
    (question.issueKey === plan.key || plan.moves.some((t) => t.key === question.issueKey));
  if (kept) request.questionId = question.id;
  else if (words.trim() !== '') request.question = words.trim();

  if (title !== null && !plan.whole) request.title = title.trim();
  if (day !== '') request.lookAgainOn = day;
  return request;
}

/** What the corner says once the split is made. */
export function splitSentence(result: SplitResult): string {
  return result.whole ? `${result.key} is parked.` : `${result.key} split. ${result.newKey} is parked.`;
}

/** The oldest open question of a list, not counting a look back, or null. */
export function oldestOpenQuestion<Q extends { askedAt: string; id: number; lookBack: boolean }>(questions: Q[]): Q | null {
  const open = questions.filter((q) => !q.lookBack);
  if (open.length === 0) return null;
  return open.reduce((a, b) => (b.askedAt < a.askedAt || (b.askedAt === a.askedAt && b.id < a.id) ? b : a));
}

/**
 * What **Not now** beside a question opens the dialog with: the question's own
 * ticket, which the dialog ticks as blocked, and the question, which fills its
 * first field.
 */
export const notNowAsk = (
  issueKey: string,
  { id, body }: { id: number; body: string },
): { key: string; question: SplitQuestion } => ({ key: issueKey, question: { id, issueKey, body } });

/** What the corner says once a ticket is marked for a session to split. */
export const splitAskedConfirmation = (issue: { key: string; title: string }): { issueKey: string; title: string; note: string } => ({
  issueKey: issue.key,
  title: issue.title,
  note: `${issue.key} will be split by the next free runner`,
});

/** What the chicklet in the corner is raised with: the epic the work moved to, and the sentence. */
export const splitConfirmation = (result: SplitResult): { issueKey: string; title: string; note: string } => ({
  issueKey: result.newKey,
  title: result.title,
  note: splitSentence(result),
});

/** The names of the columns that shelve work, which a split does not move a ticket out of. */
export const deferredNames = (statuses: readonly Status[]): ReadonlySet<string> =>
  new Set(statuses.filter((s) => s.isDeferred).map((s) => s.name));
