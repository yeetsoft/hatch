/**
 * A transcript's lines, shaped into the turns a page draws.
 *
 * The board writes lines as they happen and writes none for a turn that ends
 * well, so how a turn ended is read off what it holds and the conversation's
 * state.
 */

import type { ConversationEvent, ConversationRunnerState, ConversationState } from '../types';

export type TurnEnd = 'open' | 'done' | 'failed' | 'stopped';

export interface TurnActivity {
  id: number;
  body: string;
  at: string;
}

export interface Turn {
  turnId: string;
  /** The person's message; empty where the turn holds none. */
  text: string;
  /** When they sent it, or the turn's first line where they did not. */
  startedAt: string;
  /** When the newest line of the turn was written. */
  lastAt: string;
  activities: TurnActivity[];
  /** The answer as markdown, empty until a first fragment. */
  answer: string;
  /** The first line of what went wrong, or null. */
  error: string | null;
  /** The runner that had it stopped answering. */
  cut: boolean;
  end: TurnEnd;
}

const firstLine = (body: string): string => body.trim().split('\n')[0]?.trim() ?? '';

export function turnsOf(events: readonly ConversationEvent[], state: ConversationState): Turn[] {
  const turns = new Map<string, Turn>();
  const interrupted = new Set<string>();
  const stopped = new Set<string>();

  for (const event of events) {
    let turn = turns.get(event.turnId);
    if (!turn) {
      turn = {
        turnId: event.turnId,
        text: '',
        startedAt: event.at,
        lastAt: event.at,
        activities: [],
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
  list.forEach((turn, index) => {
    if (stopped.has(turn.turnId)) turn.end = 'stopped';
    else if (turn.error !== null) turn.end = 'failed';
    else if (index === list.length - 1 && state !== 'idle') turn.end = 'open';
  });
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
