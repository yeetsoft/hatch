import { describe, expect, it, vi } from 'vitest';
import {
  afterWords,
  appendDecided,
  decidedRequest,
  giveVerdict,
  pitchEmptyWords,
  pitchQueue,
  turnedDownReason,
  verdictLine,
  verdictRequest,
  waitingCountWords,
  waitingRequest,
  yesWords,
} from './pitches';
import type { Pitch, PitchVerdict } from '../types';

const pitch = (id: number, over: Partial<Pitch> = {}): Pitch => ({
  id,
  projectId: 1,
  projectKey: 'PRJ',
  title: `Pitch ${id}`,
  body: 'A body',
  sourceKind: 'person',
  source: 'Sam',
  filedBy: 'Sam',
  filedByKey: false,
  state: 'waiting',
  asked: 1,
  issueKey: null,
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  verdicts: null,
  canFile: null,
  agents: null,
  ...over,
});

const verdict = (over: Partial<PitchVerdict>): PitchVerdict => ({
  id: 1,
  actor: 'Sam',
  byKey: false,
  call: 'no',
  reason: null,
  at: '2026-12-02T00:00:00Z',
  sameAsKey: null,
  ...over,
});

describe('pitchQueue', () => {
  const three = [pitch(1), pitch(2), pitch(3)];

  it('keeps the server order, oldest first, where nothing is skipped', () => {
    expect(pitchQueue(three, []).map((p) => p.id)).toEqual([1, 2, 3]);
  });

  it('sends a skipped pitch to the back, in the order skipped', () => {
    expect(pitchQueue(three, [1]).map((p) => p.id)).toEqual([2, 3, 1]);
    expect(pitchQueue(three, [1, 2]).map((p) => p.id)).toEqual([3, 1, 2]);
  });

  it('drops a skipped pitch the server no longer lists', () => {
    expect(pitchQueue([pitch(2), pitch(3)], [1]).map((p) => p.id)).toEqual([2, 3]);
  });
});

describe('the requests', () => {
  it('asks for the waiting pitches, all the server gives, in each scoped project', () => {
    const params = waitingRequest([4, 7]);
    expect(params.get('state')).toBe('waiting');
    expect(params.get('limit')).toBe('200');
    expect(params.getAll('projectId')).toEqual(['4', '7']);
  });

  it('adds no project where the scope is every project', () => {
    expect(waitingRequest([]).has('projectId')).toBe(false);
  });

  it('reads the decided past the waiting ones, with no state filter', () => {
    const params = decidedRequest([4], 3, 0);
    expect(params.has('state')).toBe(false);
    expect(params.get('offset')).toBe('3');
    expect(params.get('limit')).toBe('20');
    expect(decidedRequest([4], 3, 20).get('offset')).toBe('23');
  });

  it('pages without repeating a pitch it holds, or taking one that waits', () => {
    const held = [pitch(5, { state: 'filed' }), pitch(6, { state: 'turned_down' })];
    const more = [pitch(6, { state: 'turned_down' }), pitch(7, { state: 'filed' }), pitch(8)];
    expect(appendDecided(held, more).map((p) => p.id)).toEqual([5, 6, 7]);
  });
});

describe('turnedDownReason', () => {
  it('is the reason on the newest person\'s no', () => {
    const verdicts = [
      verdict({ id: 3, call: 'no', reason: 'Too big' }),
      verdict({ id: 2, call: 'no', reason: 'Old reason' }),
    ];
    expect(turnedDownReason(verdicts)).toBe('Too big');
  });

  it('ignores a key\'s no and a no with no reason', () => {
    expect(turnedDownReason([verdict({ byKey: true, reason: 'A session said so' })])).toBeNull();
    expect(turnedDownReason([verdict({ reason: null })])).toBeNull();
    expect(turnedDownReason(null)).toBeNull();
  });
});

describe('the words', () => {
  it('says nothing about a yes until the pitch says whether the caller may file it', () => {
    expect(yesWords(null)).toBe('');
  });

  it('says a yes files, where the caller may file', () => {
    expect(yesWords(true)).toContain('files this as an epic');
  });

  it('says a yes will not file, where the caller may not', () => {
    expect(yesWords(false)).toContain('will not file');
    expect(yesWords(false)).toContain('owner or approver');
  });

  it('counts the waiting', () => {
    expect(waitingCountWords(0)).toBe('No pitch is waiting');
    expect(waitingCountWords(1)).toBe('1 pitch waiting');
    expect(waitingCountWords(3)).toBe('3 pitches waiting');
  });

  it('points the empty state at the decided list', () => {
    expect(pitchEmptyWords()).toContain('decided list');
  });

  it('names who gave a verdict, whether a key, the call and the reason', () => {
    expect(verdictLine(verdict({ actor: 'ci', byKey: true, call: 'yes_design', reason: 'Worth it' }))).toBe(
      'ci (key) said yes, with design: Worth it',
    );
    expect(verdictLine(verdict({ call: 'yes' }))).toBe('Sam said yes');
  });

  it('says what a press that did not file left behind', () => {
    expect(afterWords('yes', 'waiting')).toContain('still waiting');
    expect(afterWords('yes', 'turned_down')).toContain('owner or approver files it');
    expect(afterWords('no', 'turned_down')).toBeNull();
    expect(afterWords('yes', 'filed')).toBeNull();
  });
});

describe('giveVerdict', () => {
  it.each(['yes', 'yes_design', 'no'] as const)('posts %s with the reason, trimmed', async (call) => {
    const send = vi.fn().mockResolvedValue(pitch(9, { state: 'turned_down' }));
    await giveVerdict(send, 9, call, '  because  ');
    expect(send).toHaveBeenCalledWith(9, { call, reason: 'because' });
  });

  it('leaves the reason out where it is blank', () => {
    expect(verdictRequest('yes', '   ')).toEqual({ call: 'yes' });
  });

  it('reports the epic a yes filed', async () => {
    const send = vi.fn().mockResolvedValue(pitch(9, { state: 'filed', issueKey: 'PRJ-12' }));
    const outcome = await giveVerdict(send, 9, 'yes', '');
    expect(outcome.filed).toBe('PRJ-12');
    expect(outcome.stillWaiting).toBe(false);
  });

  it('reports a yes that left the pitch waiting, so the queue sends it to the back', async () => {
    const send = vi.fn().mockResolvedValue(pitch(9, { state: 'waiting' }));
    const outcome = await giveVerdict(send, 9, 'yes', '');
    expect(outcome.filed).toBeNull();
    expect(outcome.stillWaiting).toBe(true);
  });

  it('reports a no as moved out of the queue', async () => {
    const send = vi.fn().mockResolvedValue(pitch(9, { state: 'turned_down' }));
    const outcome = await giveVerdict(send, 9, 'no', 'Not now');
    expect(outcome.stillWaiting).toBe(false);
    expect(outcome.filed).toBeNull();
  });
});
