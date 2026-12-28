import { describe, expect, it } from 'vitest';
import type { Conversation, ConversationRunner } from '../types';
import {
  assistantChipGlyph,
  assistantNoticeState,
  composerLock,
  otherUsable,
  pickNotice,
  pickRunner,
  usable,
} from './assistantState';
import type { Turn } from './conversationLines';

const NOW = new Date('2026-03-01T12:00:00Z');

const runner = (name: string, over: Partial<ConversationRunner> = {}): ConversationRunner => ({
  name,
  state: 'idle',
  where: null,
  agent: null,
  claimKey: null,
  why: null,
  lastSeenAt: '2026-03-01T11:59:00Z',
  live: true,
  paused: false,
  exhaustedUntil: null,
  agentDownKind: null,
  revoked: false,
  ...over,
});

const notice = (facts: ConversationRunner | null, over: { runners?: ConversationRunner[] | null; cutOff?: boolean } = {}) =>
  pickNotice({ facts, runners: over.runners === undefined ? (facts ? [facts] : []) : over.runners, cutOff: over.cutOff ?? false }, NOW);

describe('usable', () => {
  it('needs a live, on runner with usage and an agent', () => {
    expect(usable(runner('A'), NOW)).toBe(true);
    expect(usable(runner('A', { live: false }), NOW)).toBe(false);
    expect(usable(runner('A', { state: 'off' }), NOW)).toBe(false);
    expect(usable(runner('A', { agentDownKind: 'signed-out' }), NOW)).toBe(false);
    expect(usable(runner('A', { exhaustedUntil: '2026-03-01T14:00:00Z' }), NOW)).toBe(false);
  });

  it('takes usage that is already back', () => {
    expect(usable(runner('A', { exhaustedUntil: '2026-03-01T11:00:00Z' }), NOW)).toBe(true);
  });
});

describe('pickNotice', () => {
  it('says nothing where all is well, or where there is no runner at all', () => {
    expect(notice(runner('A'))).toBeNull();
    expect(notice(null, { runners: [] })).toBeNull();
  });

  it('names each state', () => {
    expect(notice(runner('A', { revoked: true, live: false }))).toEqual({ kind: 'revoked', runner: 'A' });
    expect(notice(runner('A', { state: 'off', why: 'switched off' }))).toEqual({ kind: 'off', runner: 'A', why: 'switched off' });
    expect(notice(runner('A', { exhaustedUntil: '2026-03-01T14:00:00Z' }))).toEqual({
      kind: 'usage',
      runner: 'A',
      until: '2026-03-01T14:00:00Z',
    });
    expect(notice(runner('A', { agentDownKind: 'signed-out' }))).toEqual({
      kind: 'agent',
      runner: 'A',
      failure: 'agent-signed-out',
    });
    expect(notice(runner('A', { agentDownKind: 'not-starting' }))).toMatchObject({ failure: 'agent-not-starting' });
    expect(notice(runner('A'), { cutOff: true })).toEqual({ kind: 'cut', runner: 'A' });
    expect(notice(runner('A', { paused: true }))).toEqual({ kind: 'paused', runner: 'A' });
  });

  it('says none is running only where no runner is live', () => {
    const a = runner('A', { live: false });
    expect(notice(a)).toEqual({ kind: 'none' });
    expect(notice(a, { runners: [a, runner('B')] })).toBeNull();
  });

  it('takes the first that holds', () => {
    const everything = runner('A', {
      revoked: true,
      paused: true,
      exhaustedUntil: '2026-03-01T14:00:00Z',
      agentDownKind: 'signed-out',
    });
    expect(notice(everything, { cutOff: true })?.kind).toBe('revoked');
    expect(notice({ ...everything, revoked: false }, { cutOff: true })?.kind).toBe('usage');
    expect(notice({ ...everything, revoked: false, exhaustedUntil: null }, { cutOff: true })?.kind).toBe('agent');
    expect(notice({ ...everything, revoked: false, exhaustedUntil: null, agentDownKind: null }, { cutOff: true })?.kind).toBe('cut');
  });

  it('calls an off runner that is not live "none running" where nothing is, else "off"', () => {
    const off = runner('A', { state: 'off', live: false, why: 'switched off' });
    expect(notice(off)?.kind).toBe('none');
    expect(notice(off, { runners: [off, runner('B')] })).toEqual({ kind: 'off', runner: 'A', why: 'switched off' });
  });
});

describe('composerLock', () => {
  it('turns Send off until usage is back', () => {
    const lock = composerLock({ kind: 'usage', runner: 'A', until: '2026-03-01T14:00:00Z' }, NOW);
    expect(lock.locked).toBe(true);
    expect(lock.placeholder).toMatch(/^Send is off until /);
  });

  it('shuts the box, without Stop, for a revoked key, and leaves a signed-out agent typing', () => {
    expect(composerLock({ kind: 'revoked', runner: 'A' }, NOW)).toEqual({ locked: true, noStop: true });
    expect(composerLock({ kind: 'agent', runner: 'A', failure: 'agent-signed-out' }, NOW).locked).toBe(false);
    expect(composerLock(null, NOW).locked).toBe(false);
  });
});

describe('assistantChipGlyph', () => {
  it('lets paused, spent and down beat idle', () => {
    expect(assistantChipGlyph(runner('A'), 'idle', NOW)).toBe('idle');
    expect(assistantChipGlyph(runner('A'), 'working', NOW)).toBe('working');
    expect(assistantChipGlyph(runner('A', { paused: true }), 'idle', NOW)).toBe('paused');
    expect(assistantChipGlyph(runner('A', { exhaustedUntil: '2026-03-01T14:00:00Z' }), 'idle', NOW)).toBe('exhausted');
    expect(assistantChipGlyph(runner('A', { agentDownKind: 'not-starting' }), 'idle', NOW)).toBe('agent-down');
    expect(assistantChipGlyph(runner('A', { revoked: true }), 'off', NOW)).toBe('gone');
    expect(assistantChipGlyph(null, 'off', NOW)).toBe('gone');
  });
});

describe('choosing a runner', () => {
  const off = runner('Quark', { state: 'off', live: false });
  const good = runner('Pipette');

  it('prefers the one picked, then the first usable, then the first', () => {
    expect(pickRunner([off, good], 'Quark', NOW)?.name).toBe('Quark');
    expect(pickRunner([off, good], null, NOW)?.name).toBe('Pipette');
    expect(pickRunner([off], null, NOW)?.name).toBe('Quark');
    expect(pickRunner(null, null, NOW)).toBeNull();
  });

  it('offers another usable runner, never the one in trouble', () => {
    expect(otherUsable([runner('Nimbus'), good], 'Nimbus', NOW)?.name).toBe('Pipette');
    expect(otherUsable([runner('Nimbus')], 'Nimbus', NOW)).toBeNull();
  });
});

describe('assistantNoticeState', () => {
  const turn = (over: Partial<Turn> = {}): Turn => ({
    turnId: 't1',
    firstId: 1,
    text: 'What is open?',
    startedAt: '2026-03-01T11:58:00Z',
    lastAt: '2026-03-01T11:58:10Z',
    activities: [],
    receipts: [],
    answer: '',
    error: null,
    cut: false,
    end: 'open',
    ...over,
  });
  const conversation = (over: Partial<Conversation> = {}) =>
    ({ runner: 'Nimbus', runnerFacts: runner('Nimbus'), cutOff: false, ...over }) as Conversation;

  it('offers Try again on a cut-off turn, live or ended', () => {
    const live = assistantNoticeState(
      { conversation: conversation({ cutOff: true }), runner: null, runners: [runner('Nimbus')], turns: [turn()] },
      NOW,
    );
    expect(live.notice?.kind).toBe('cut');
    expect(live.retryTurn?.text).toBe('What is open?');
    expect(live.cutNoticed).toBe('t1');

    const ended = assistantNoticeState(
      { conversation: conversation(), runner: null, runners: [runner('Nimbus')], turns: [turn({ cut: true, end: 'failed' })] },
      NOW,
    );
    expect(ended.notice?.kind).toBe('cut');
  });

  it('reads the conversation’s own facts, else the runner list', () => {
    const own = assistantNoticeState(
      { conversation: conversation({ runnerFacts: null }), runner: null, runners: [runner('Nimbus', { paused: true })], turns: [] },
      NOW,
    );
    expect(own.notice?.kind).toBe('paused');
  });

  it('reads the picked runner for a conversation not yet started', () => {
    const fresh = assistantNoticeState(
      { conversation: null, runner: runner('A', { exhaustedUntil: '2026-03-01T14:00:00Z' }), runners: [runner('A')], turns: [] },
      NOW,
    );
    expect(fresh.notice?.kind).toBe('usage');
    expect(fresh.lock.locked).toBe(true);
    expect(fresh.retryTurn).toBeNull();
  });
});
