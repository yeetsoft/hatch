import { describe, expect, it, vi } from 'vitest';
import {
  afterWords,
  agentsWords,
  agentsSaidNo,
  appendDecided,
  askedWords,
  choiceParam,
  countFor,
  decidedRequest,
  defaultChoice,
  giveVerdict,
  ORDER_KEY,
  orderWords,
  outsideWords,
  parseChoice,
  parseOrder,
  pitchEmptyWords,
  pitchQueue,
  positionWords,
  readOrder,
  resolveChoice,
  saveOrder,
  sourceItems,
  startingOrder,
  tallyRequest,
  tallyTotal,
  turnedDownReason,
  verdictLine,
  verdictRequest,
  waitingCountWords,
  waitingRequest,
  yesWords,
} from './pitches';
import type { Choice } from './pitches';
import type { Pitch, PitchSourceCount, PitchVerdict } from '../types';

const own: Choice = { kind: 'own' };
const from = (source: string): Choice => ({ kind: 'outside', source });
const tally = (...rows: [PitchSourceCount['sourceKind'], string | null, number][]): PitchSourceCount[] =>
  rows.map(([sourceKind, source, count]) => ({ sourceKind, source, count }));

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
    const params = waitingRequest([4, 7], own, 'oldest');
    expect(params.get('state')).toBe('waiting');
    expect(params.get('limit')).toBe('200');
    expect(params.getAll('projectId')).toEqual(['4', '7']);
  });

  it('adds no project where the scope is every project', () => {
    expect(waitingRequest([], own, 'oldest').has('projectId')).toBe(false);
  });

  it('asks for the three own kinds, and sends no order for the oldest', () => {
    const params = waitingRequest([], own, 'oldest');
    expect(params.getAll('sourceKind')).toEqual(['brainstorm', 'person', 'key']);
    expect(params.has('source')).toBe(false);
    expect(params.has('order')).toBe(false);
  });

  it('asks for one outside source, in the order chosen', () => {
    const params = waitingRequest([4], from('sentinel'), 'agents');
    expect(params.getAll('sourceKind')).toEqual(['outside']);
    expect(params.get('source')).toBe('sentinel');
    expect(params.get('order')).toBe('agents');
    expect(waitingRequest([], own, 'asked').get('order')).toBe('asked');
  });

  it('counts the waiting by source in each scoped project', () => {
    const params = tallyRequest([4, 7]);
    expect(params.get('state')).toBe('waiting');
    expect(params.getAll('projectId')).toEqual(['4', '7']);
    expect(tallyRequest([]).has('projectId')).toBe(false);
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
    expect(yesWords(null, null)).toBe('');
  });

  it('says a yes files, where the caller may file', () => {
    expect(yesWords(true, false)).toContain('files this as an epic');
  });

  it('says a yes makes an area, where the project has a ladder', () => {
    expect(yesWords(true, true)).toContain('makes this an area');
    expect(yesWords(true, true)).not.toContain('epic');
    expect(yesWords(false, true)).toContain('will not file');
  });

  it('says a yes will not file, where the caller may not', () => {
    expect(yesWords(false, false)).toContain('will not file');
    expect(yesWords(false, false)).toContain('owner or approver');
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
    expect(verdictLine(verdict({ actor: 'ci', byKey: true, call: 'yes', started: true, reason: 'Worth it' }))).toBe(
      'ci (key) said yes, and started it: Worth it',
    );
    expect(verdictLine(verdict({ actor: 'ci', byKey: true, call: 'yes_design', started: true }))).toBe(
      'ci (key) said yes, with design, and started it',
    );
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

  it('reports the area a yes made, and no epic', async () => {
    const send = vi.fn().mockResolvedValue(pitch(9, { state: 'filed', issueKey: null, area: { id: 4, name: 'Alerts' } }));
    const outcome = await giveVerdict(send, 9, 'yes', '');
    expect(outcome.area).toEqual({ id: 4, name: 'Alerts' });
    expect(outcome.filed).toBeNull();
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

describe('the choice of whose pitches', () => {
  const counts = tally(['outside', 'sentinel', 5], ['person', null, 2], ['brainstorm', null, 1], ['outside', 'audit', 5]);

  it('counts the own kinds together, and an outside source on its own', () => {
    expect(countFor(counts, own)).toBe(3);
    expect(countFor(counts, from('sentinel'))).toBe(5);
    expect(countFor(counts, from('nobody'))).toBe(0);
    expect(tallyTotal(counts)).toBe(13);
  });

  it('starts on the own pitches where any wait', () => {
    expect(defaultChoice(counts)).toEqual(own);
  });

  it('starts on the outside source with most waiting where no own pitch does, ties by name', () => {
    expect(defaultChoice(tally(['outside', 'sentinel', 5], ['outside', 'audit', 5], ['outside', 'zed', 2]))).toEqual(from('audit'));
    expect(defaultChoice(tally(['outside', 'zed', 9], ['outside', 'audit', 5]))).toEqual(from('zed'));
  });

  it('starts on own where nothing waits at all', () => {
    expect(defaultChoice([])).toEqual(own);
  });

  it('writes own, or the bare source name', () => {
    expect(choiceParam(own)).toBe('own');
    expect(choiceParam(from('sentinel'))).toBe('sentinel');
    expect(choiceParam(from('own'))).toBe('outside:own');
  });

  it('reads all three forms back, and nothing from nothing', () => {
    expect(parseChoice('own')).toEqual(own);
    expect(parseChoice('sentinel')).toEqual(from('sentinel'));
    expect(parseChoice('outside:own')).toEqual(from('own'));
    expect(parseChoice('outside:')).toBeNull();
    expect(parseChoice('')).toBeNull();
    expect(parseChoice(null)).toBeNull();
  });

  it('takes a from with something waiting over the default', () => {
    expect(resolveChoice('sentinel', counts, null)).toEqual(from('sentinel'));
  });

  it('falls back to the default for a from with nothing waiting', () => {
    expect(resolveChoice('nobody', counts, null)).toEqual(own);
    expect(resolveChoice('own', tally(['outside', 'zed', 2]), null)).toEqual(from('zed'));
  });

  it('keeps what it chose, even once emptied, so finishing a queue does not jump to another', () => {
    const emptied = tally(['outside', 'sentinel', 5]);
    expect(resolveChoice(null, emptied, own)).toEqual(own);
    expect(resolveChoice('own', emptied, own)).toEqual(own);
    expect(resolveChoice('nobody', emptied, own)).toEqual(own);
  });

  it('lists own, then each outside source with its count, and keeps an emptied choice at 0', () => {
    expect(sourceItems(counts, own).map((i) => [i.label, i.count])).toEqual([
      ['Own pitches', 3],
      ['From audit', 5],
      ['From sentinel', 5],
    ]);
    const items = sourceItems(tally(['outside', 'sentinel', 5]), own);
    expect(items.map((i) => [i.label, i.count])).toEqual([['Own pitches', 0], ['From sentinel', 5]]);
    expect(sourceItems(tally(['person', null, 1]), from('gone')).map((i) => [i.label, i.count])).toEqual([
      ['Own pitches', 1],
      ['From gone', 0],
    ]);
  });
});

describe('the order', () => {
  const store = (held: Record<string, string> = {}) => ({
    getItem: (k: string) => held[k] ?? null,
    setItem: (k: string, v: string) => void (held[k] = v),
  });

  it('is no pick unless the tab chose one, and anything unknown is no pick', () => {
    expect(parseOrder(null)).toBeNull();
    expect(parseOrder('agents')).toBe('agents');
    expect(parseOrder('asked')).toBe('asked');
    expect(parseOrder('newest')).toBeNull();
    expect(readOrder(store({ [ORDER_KEY]: 'weird' }))).toBeNull();
  });

  it('keeps the order in the tab and reads it back', () => {
    const tab = store();
    saveOrder(tab, 'asked');
    expect(readOrder(tab)).toBe('asked');
  });

  it('survives a tab with no storage, or storage that throws', () => {
    const locked = {
      getItem: () => {
        throw new Error('locked');
      },
      setItem: () => {
        throw new Error('locked');
      },
    };
    expect(readOrder(null)).toBeNull();
    expect(readOrder(locked)).toBeNull();
    expect(() => saveOrder(locked, 'agents')).not.toThrow();
    expect(() => saveOrder(null, 'agents')).not.toThrow();
  });

  it('ends the position line with the order', () => {
    expect(orderWords('oldest')).toBe('oldest first');
    expect(orderWords('agents')).toBe("agents' pick");
    expect(orderWords('asked')).toBe('most asked for');
  });

  it('starts an outside queue at the agents\' pick and the own queue at oldest first', () => {
    expect(startingOrder(own)).toBe('oldest');
    expect(startingOrder(from('sentinel'))).toBe('agents');
    expect(startingOrder(from('own'))).toBe('agents');
  });

  const said = (yes: number, yesDesign: number, no: number) => ({ yes, yesDesign, no });

  it('counts a pitch every agent said no to, and no other', () => {
    expect(agentsSaidNo([pitch(1, { agents: said(0, 0, 1) }), pitch(2, { agents: said(0, 0, 3) })])).toBe(2);
    expect(agentsSaidNo([pitch(1, { agents: said(1, 0, 1) })])).toBe(0);
    expect(agentsSaidNo([pitch(1, { agents: said(0, 1, 2) })])).toBe(0);
    expect(agentsSaidNo([pitch(1, { agents: null }), pitch(2, { agents: said(0, 0, 0) })])).toBe(0);
  });

  it('says how many the agents said no to only where some did', () => {
    const none = [pitch(1), pitch(2), pitch(3)];
    expect(positionWords(none, none[0], 'agents')).toBe("1 of 3, agents' pick");
    const some = [pitch(1), pitch(2, { agents: said(0, 0, 1) }), pitch(3, { agents: said(0, 0, 2) })];
    expect(positionWords(some, some[0], 'agents')).toBe("1 of 3, agents' pick, 2 the agents said no to");
    expect(positionWords(some, some[2], 'oldest')).toBe('3 of 3, oldest first, 2 the agents said no to');
  });
});

describe('what an outside pitch says', () => {
  it('reads the agents as one line, leaving out a part at zero', () => {
    expect(agentsWords({ yes: 2, yesDesign: 1, no: 1 })).toBe('Agents: 2 yes, 1 yes with design, 1 no');
    expect(agentsWords({ yes: 2, yesDesign: 0, no: 1 })).toBe('Agents: 2 yes, 1 no');
    expect(agentsWords({ yes: 0, yesDesign: 0, no: 3 })).toBe('Agents: 3 no');
  });

  it('says nothing where no agent has called, or the pitch carries none', () => {
    expect(agentsWords({ yes: 0, yesDesign: 0, no: 0 })).toBeNull();
    expect(agentsWords(null)).toBeNull();
  });

  it('says how often it was asked only for a repeat', () => {
    expect(askedWords(14)).toBe('asked for 14 times');
    expect(askedWords(2)).toBe('asked for 2 times');
    expect(askedWords(1)).toBeNull();
  });

  it('names the source and says it is shown as sent', () => {
    expect(outsideWords('sentinel')).toContain('sentinel');
    expect(outsideWords('sentinel')).toContain('outside');
    expect(outsideWords('sentinel')).toContain('as sent');
  });

  it('names the source in the empty state of an outside queue', () => {
    expect(pitchEmptyWords(from('sentinel'))).toContain('sentinel');
    expect(pitchEmptyWords(own)).toBe(pitchEmptyWords());
  });
});
