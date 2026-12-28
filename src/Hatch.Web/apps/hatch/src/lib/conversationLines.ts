/**
 * A transcript's lines, shaped into the turns a page draws.
 *
 * The board writes lines as they happen and writes none for a turn that ends
 * well, so how a turn ended is read off what it holds and the conversation's
 * state.
 */

import type { ConversationEvent, ConversationReceipt, ConversationRunnerState, ConversationState } from '../types';

export type TurnEnd = 'open' | 'done' | 'failed' | 'stopped';

export interface TurnActivity {
  id: number;
  body: string;
  at: string;
}

export interface Turn {
  turnId: string;
  /** The id of its first line, which places a takeover's mark among the turns. */
  firstId: number;
  /** The person's message; empty where the turn holds none. */
  text: string;
  /** When they sent it, or the turn's first line where they did not. */
  startedAt: string;
  /** When the newest line of the turn was written. */
  lastAt: string;
  activities: TurnActivity[];
  /** What the turn did to the board, oldest first, as the board recorded it. */
  receipts: ConversationReceipt[];
  /** The answer as markdown, empty until a first fragment. */
  answer: string;
  /** The first line of what went wrong, or null. */
  error: string | null;
  /** The runner that had it stopped answering. */
  cut: boolean;
  end: TurnEnd;
}

const firstLine = (body: string): string => body.trim().split('\n')[0]?.trim() ?? '';

export function turnsOf(
  events: readonly ConversationEvent[],
  state: ConversationState,
  receipts: readonly ConversationReceipt[] = [],
): Turn[] {
  const turns = new Map<string, Turn>();
  const interrupted = new Set<string>();
  const stopped = new Set<string>();

  for (const event of events) {
    /* The takeover's own lines are no part of a turn, and two of them name none. */
    if (event.kind === 'offer' || event.kind === 'takeover' || event.kind === 'returned') continue;

    let turn = turns.get(event.turnId);
    if (!turn) {
      turn = {
        turnId: event.turnId,
        firstId: event.id,
        text: '',
        startedAt: event.at,
        lastAt: event.at,
        activities: [],
        receipts: [],
        answer: '',
        error: null,
        cut: false,
        end: 'done',
      };
      turns.set(event.turnId, turn);
    }
    turn.lastAt = event.at;

    switch (event.kind) {
      case 'user':
        turn.text = event.body;
        turn.startedAt = event.at;
        break;
      case 'activity':
        turn.activities.push({ id: event.id, body: event.body, at: event.at });
        if (turn.answer !== '') interrupted.add(event.turnId);
        break;
      case 'text':
        /* Fragments are cut anywhere, mid-word included, and carry no break of
           their own. Only a tool call between two of them ends a paragraph. */
        if (interrupted.delete(event.turnId)) turn.answer = `${turn.answer.replace(/\n+$/, '')}\n\n`;
        turn.answer += event.body;
        break;
      case 'error':
        turn.error = firstLine(event.body);
        break;
      case 'cut':
        turn.error = firstLine(event.body);
        turn.cut = true;
        break;
      case 'stopped':
        stopped.add(event.turnId);
        break;
    }
  }

  const list = [...turns.values()];

  /* A receipt goes in the turn that was open when the board wrote it. One with
     no turn, or a turn this read has no lines of yet, goes on the last. */
  for (const receipt of receipts) {
    const turn = (receipt.turnId !== null ? turns.get(receipt.turnId) : undefined) ?? list.at(-1);
    turn?.receipts.push(receipt);
  }
  list.forEach((turn, index) => {
    if (stopped.has(turn.turnId)) turn.end = 'stopped';
    else if (turn.error !== null) turn.end = 'failed';
    else if (index === list.length - 1 && state !== 'idle') turn.end = 'open';
  });
  return list;
}

/** The machine taken or given back, drawn between turns. */
export interface TakeoverMark {
  id: number;
  at: string;
  kind: 'takeover' | 'returned';
  summary: string;
  /** What was set aside and where, one a line; empty for a `takeover`. */
  details: string[];
}

export function marksOf(events: readonly ConversationEvent[]): TakeoverMark[] {
  const marks: TakeoverMark[] = [];
  for (const { id, at, kind, body } of events) {
    if (kind !== 'takeover' && kind !== 'returned') continue;
    const [summary = '', ...rest] = body.trim().split('\n');
    const details = rest.map((line) => line.trim().replace(/^- /, '')).filter((line) => line !== '');
    marks.push({ id, at, kind, summary: summary.trim(), details });
  }
  return marks;
}

/** The newest offer to take the machine over that no takeover has happened since, or null. */
export function latestOffer(events: readonly ConversationEvent[]): ConversationEvent | null {
  let offer: ConversationEvent | null = null;
  for (const event of events) {
    if (event.kind === 'offer') offer = event;
    else if (event.kind === 'takeover' || event.kind === 'returned') offer = null;
  }
  return offer;
}

/** A ticket the conversation touched, and the last thing it did to it. */
export interface Touched {
  issueKey: string;
  type: string;
  title: string;
  verb: string;
}

/** One entry per ticket, with the verb of the latest receipt for it, newest first. */
export function touched(receipts: readonly ConversationReceipt[]): Touched[] {
  const seen = new Set<string>();
  const list: Touched[] = [];
  for (const receipt of [...receipts].sort((a, b) => b.id - a.id)) {
    if (seen.has(receipt.issueKey)) continue;
    seen.add(receipt.issueKey);
    list.push({ issueKey: receipt.issueKey, type: receipt.type, title: receipt.title, verb: receipt.verb });
  }
  return list;
}

/** What a conversation is called before its first message names it. */
export const conversationTitle = (title: string | null | undefined): string => title || 'New conversation';

export const runnerStateWord = (state: ConversationRunnerState): string =>
  state === 'idle' ? 'Idle' : state === 'working' ? 'Working' : 'Off';

/** The shape `RunnerGlyph` draws for a runner as a conversation sees it. */
export const runnerGlyphOf = (state: ConversationRunnerState): 'idle' | 'working' | 'gone' =>
  state === 'off' ? 'gone' : state;

export const runnerGlyphLabel = (name: string, state: ConversationRunnerState): string =>
  `${name || 'The runner'} is ${runnerStateWord(state).toLowerCase()}`;

/** `9 s`, `3 min`, `3 min 12 s`. */
export function durationPhrase(ms: number): string {
  const seconds = Math.max(0, Math.round(ms / 1000));
  if (seconds < 60) return `${seconds} s`;
  const minutes = Math.floor(seconds / 60);
  const rest = seconds % 60;
  return rest === 0 ? `${minutes} min` : `${minutes} min ${rest} s`;
}

/** What an ended turn's activities fold to, or null where it ran nothing. */
export function ranPhrase(turn: Turn): string | null {
  const count = turn.activities.length;
  if (count === 0) return null;
  const took = durationPhrase(Date.parse(turn.lastAt) - Date.parse(turn.startedAt));
  return `ran ${count} ${count === 1 ? 'command' : 'commands'} · ${took}`;
}

/** The one line under an open turn: the newest thing it did, or what it waits on,
    and for how long. Kept apart so the ticking count is not read out. */
export function workingLine(turn: Turn, state: ConversationState, runner: string, now: Date): { what: string; took: string } {
  const latest = turn.activities.at(-1)?.body;
  return {
    what: latest ?? (state === 'queued' ? `waiting for ${runner || 'the runner'}` : 'working'),
    took: durationPhrase(now.getTime() - Date.parse(turn.startedAt)),
  };
}
