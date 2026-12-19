/**
 * Why a runner cannot answer, and what the Assistant says about it.
 *
 * The server sends facts (`ConversationRunner`): is a session answering, is the
 * account out of usage, is the agent down, is the key revoked. This turns them
 * into the one notice a person reads, so a page and the docked panel agree.
 */

import type { Conversation, ConversationRunner, ConversationRunnerState } from '../types';
import { resetClockWords } from './attention';
import { runnerGlyphOf, type Turn } from './conversationLines';
import type { RunnerGlyphState } from './runners';

/** What the notice is about. The first of these that holds is the one drawn. */
export type Notice =
  | { kind: 'revoked'; runner: string }
  | { kind: 'off'; runner: string; why: string | null }
  | { kind: 'usage'; runner: string; until: string }
  | { kind: 'agent'; runner: string; failure: 'agent-signed-out' | 'agent-not-starting' }
  | { kind: 'cut'; runner: string }
  | { kind: 'none' }
  | { kind: 'paused'; runner: string };

const stillAhead = (until: string | null, now: Date): until is string =>
  until !== null && Date.parse(until) > now.getTime();

/** Whether a conversation could be carried on with this runner right now. */
export function usable(runner: ConversationRunner, now: Date = new Date()): boolean {
  return (
    runner.live &&
    runner.state !== 'off' &&
    !runner.revoked &&
    !stillAhead(runner.exhaustedUntil, now) &&
    runner.agentDownKind === null
  );
}

/** The failure kind `lib/runners.ts` words an agent that is down: the DTO's bare kind, prefixed. */
const agentFailure = (kind: string): 'agent-signed-out' | 'agent-not-starting' =>
  kind === 'signed-out' ? 'agent-signed-out' : 'agent-not-starting';

/**
 * The one notice to draw, or null where nothing is wrong.
 *
 * `facts` is the runner the conversation is on (or the one a new conversation
 * would start on). `runners` is every runner the caller has, for "none is
 * running". `cutOff` is that the open turn's runner has gone quiet, or that
 * the last turn ended cut.
 */
export function pickNotice(
  input: { facts: ConversationRunner | null; runners: readonly ConversationRunner[] | null; cutOff: boolean },
  now: Date,
): Notice | null {
  const { facts, runners, cutOff } = input;

  if (facts) {
    if (facts.revoked) return { kind: 'revoked', runner: facts.name };
    if (facts.state === 'off' && facts.live) return { kind: 'off', runner: facts.name, why: facts.why };
    if (stillAhead(facts.exhaustedUntil, now)) return { kind: 'usage', runner: facts.name, until: facts.exhaustedUntil! };
    if (facts.agentDownKind !== null)
      return { kind: 'agent', runner: facts.name, failure: agentFailure(facts.agentDownKind) };
    if (cutOff) return { kind: 'cut', runner: facts.name };
  }

  if (runners !== null && runners.length > 0 && !runners.some((r) => r.live)) return { kind: 'none' };

  /* Off and not running, while another runner is: the box is off, and says why. */
  if (facts?.state === 'off') return { kind: 'off', runner: facts.name, why: facts.why };

  if (facts?.paused) return { kind: 'paused', runner: facts.name };
  return null;
}

/** What the box does under a notice. */
export interface ComposerLock {
  /** The box is greyed and nothing is sent. */
  locked: boolean;
  /** Replaces the box's own placeholder. */
  placeholder?: string;
  /** No Stop: there is nothing running that Stop could reach. */
  noStop?: boolean;
}

export function composerLock(notice: Notice | null, now: Date): ComposerLock {
  switch (notice?.kind) {
    case 'usage': {
      const clock = resetClockWords(new Date(notice.until), now);
      return { locked: true, placeholder: clock ? `Send is off until ${clock}` : 'Send is off until usage is back' };
    }
    case 'revoked':
      return { locked: true, noStop: true };
    case 'off':
      return { locked: true };
    default:
      return { locked: false };
  }
}

/**
 * The glyph beside the runner's name. What the runner's own state gives
 * (`idle`, `working`, `gone`) is outranked by a key that is revoked, an agent
 * that is down, usage that is spent, or a pause.
 */
export function assistantChipGlyph(
  facts: ConversationRunner | null,
  state: ConversationRunnerState,
  now: Date = new Date(),
): RunnerGlyphState {
  if (facts?.revoked) return 'gone';
  if (facts?.agentDownKind) return 'agent-down';
  if (facts && stillAhead(facts.exhaustedUntil, now)) return 'exhausted';
  if (facts?.paused) return 'paused';
  return runnerGlyphOf(state);
}

/** The words a screen reader gets for the glyph. */
export function assistantChipLabel(name: string, glyph: RunnerGlyphState): string {
  const who = name || 'The runner';
  switch (glyph) {
    case 'gone':
      return `${who} is off`;
    case 'agent-down':
      return `${who}'s agent is down`;
    case 'exhausted':
      return `${who} is out of usage`;
    case 'paused':
      return `${who} is paused`;
    case 'working':
      return `${who} is working`;
    default:
      return `${who} is idle`;
  }
}

/** The runner that is picked, else the first that could answer, else the first. */
export function pickRunner(
  runners: readonly ConversationRunner[] | null,
  picked: string | null,
  now: Date = new Date(),
): ConversationRunner | null {
  if (runners === null) return null;
  return runners.find((r) => r.name === picked) ?? runners.find((r) => usable(r, now)) ?? runners[0] ?? null;
}

/** The first runner other than `current` that could answer, for "Carry on with". */
export const otherUsable = (
  runners: readonly ConversationRunner[] | null,
  current: string,
  now: Date = new Date(),
): ConversationRunner | null => runners?.find((r) => r.name !== current && usable(r, now)) ?? null;

/** Everything a host draws about a runner that cannot answer, worked out once. */
export interface AssistantNoticeState {
  facts: ConversationRunner | null;
  notice: Notice | null;
  lock: ComposerLock;
  /** The turn Try again says again, where the notice is a cut-off one. */
  retryTurn: Turn | null;
  /** The turn whose cut-off the notice already tells. */
  cutNoticed: string | null;
}

/**
 * `conversation` is the open one, or null for the box that starts one; `runner`
 * is the runner a new conversation would start on.
 */
export function assistantNoticeState(
  input: {
    conversation: Conversation | null;
    runner: ConversationRunner | null;
    runners: readonly ConversationRunner[] | null;
    turns: readonly Turn[];
  },
  now: Date,
): AssistantNoticeState {
  const { conversation, runner, runners, turns } = input;
  const facts = conversation
    ? (conversation.runnerFacts ?? runners?.find((r) => r.name === conversation.runner) ?? null)
    : runner;
  const last = turns.at(-1) ?? null;
  const cutOff = conversation !== null && (conversation.cutOff || (last?.cut ?? false));
  const notice = pickNotice({ facts, runners, cutOff }, now);
  const cut = notice?.kind === 'cut';
  return {
    facts,
    notice,
    lock: composerLock(notice, now),
    retryTurn: cut && last && last.text !== '' ? last : null,
    cutNoticed: cut ? (last?.turnId ?? null) : null,
  };
}
