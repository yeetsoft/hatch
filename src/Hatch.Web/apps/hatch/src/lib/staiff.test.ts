import { describe, expect, it } from 'vitest';
import {
  correctedWords,
  costWords,
  didDetailWords,
  didWords,
  dollarWords,
  holdsWords,
  lookAtWords,
  notebookDiff,
  outcomeWords,
  parseNotebook,
  parseProposals,
  parseRead,
  parseSay,
  passRowWords,
  quietWords,
  staiffCoversWholeBoard,
  staiffTop,
  threadSubject,
  timeline,
  wakeWords,
  waitingShown,
} from './staiff';
import { staiffStoppedWords, whySentence } from './attention';
import type { Part, PartLook, PartPassRow, WaitingItem } from '../types';

const NOW = new Date('2026-12-24T12:00:00Z');
const ago = (minutes: number): string => new Date(NOW.getTime() - minutes * 60_000).toISOString();

const part = (over: Partial<Part> = {}, state: Partial<NonNullable<Part['state']>> = {}): Part => ({
  name: 'board',
  runner: 'main-runner',
  glanceModel: 'haiku',
  lookModel: 'sonnet',
  gapMinutes: 15,
  passesPerDay: 48,
  askedAt: null,
  askedBy: null,
  lastPass: null,
  openPass: null,
  lastLookAt: null,
  state: { on: true, stopped: false, why: null, lastLookAt: ago(2), lastPassAt: ago(30), ...state },
  ...over,
});

const pass = (over: Partial<PartPassRow> = {}): PartPassRow => ({
  id: 1,
  createdAt: ago(30),
  wokeBy: [{ kind: 'change', sentence: 'HA-1 moved to In Review' }],
  stage: 'glance',
  takenAt: ago(29),
  endedAt: ago(28),
  outcome: 'done',
  why: null,
  glanceModel: 'haiku',
  glanceTokens: 1200,
  glanceCost: 0.0042,
  lookModel: null,
  lookTokens: 0,
  lookCost: 0,
  ...over,
});

describe('staiffTop', () => {
  it('says nothing before the server has answered, or from one that predates the state', () => {
    expect(staiffTop(null, NOW)).toBeNull();
    expect(staiffTop(part({ state: null }), NOW)).toBeNull();
  });

  it('says only that it is off, with no lines, where no runner is named', () => {
    expect(staiffTop(part({ runner: null }, { on: false }), NOW)).toEqual({ headline: 'Off', lines: [], danger: false, why: null });
  });

  it('says on, the runner, and how long ago the last pass and look were', () => {
    expect(staiffTop(part(), NOW)).toEqual({
      headline: 'On',
      lines: ['Runner main-runner', 'Last pass 30 minutes ago', 'Last look 2 minutes ago'],
      danger: false,
      why: null,
    });
  });

  it('names no runner where the board has none to name, as when its key is gone', () => {
    const top = staiffTop(part({ runner: null }, { stopped: true, why: 'its runner is gone' }), NOW);
    expect(top?.lines).toEqual(['Last pass 30 minutes ago', 'Last look 2 minutes ago']);
  });

  it('says there has been no pass or look yet', () => {
    const top = staiffTop(part({}, { lastPassAt: null, lastLookAt: null }), NOW);
    expect(top?.lines).toEqual(['Runner main-runner', 'No pass yet', 'No look yet']);
  });

  it('says stopped in danger, with the board’s reason', () => {
    const top = staiffTop(part({}, { stopped: true, why: 'its runner is gone' }), NOW);
    expect(top).toMatchObject({ headline: 'Stopped', danger: true, why: 'Its runner is gone.' });
  });
});

describe('what a pass row says', () => {
  it('joins what woke it, and says when none was kept', () => {
    expect(wakeWords(pass({ wokeBy: [{ kind: 'change', sentence: 'a' }, { kind: 'time', sentence: 'b' }] }))).toBe('a; b');
    expect(wakeWords(pass({ wokeBy: [] }))).toBe('No reason was kept');
  });

  it('says how it ended, with the reason where it did not end well', () => {
    expect(outcomeWords(pass())).toBe('Done');
    expect(outcomeWords(pass({ outcome: null, endedAt: null }))).toBe('Open');
    expect(outcomeWords(pass({ outcome: null, stage: 'look' }))).toBe('Open, taking a closer look');
    expect(outcomeWords(pass({ outcome: 'refused', why: 'It named no ticket' }))).toBe('Refused: It named no ticket');
    expect(outcomeWords(pass({ outcome: 'failed', why: null }))).toBe('Failed');
    expect(outcomeWords(pass({ outcome: 'lost', why: 'No runner' }))).toBe('Lost: No runner');
  });

  it('says the cost to a cheap fraction of a cent, and no cost where nothing was spent', () => {
    expect(dollarWords(0.0042)).toBe('$0.0042');
    expect(dollarWords(0.5)).toBe('$0.50');
    expect(dollarWords(0)).toBe('$0.00');
    expect(costWords(pass())).toBe('$0.0042, 1200 tokens');
    expect(costWords(pass({ glanceCost: 0.01, glanceTokens: 1, lookCost: 0.02, lookTokens: 4 }))).toBe('$0.03, 5 tokens');
    expect(costWords(pass({ glanceCost: 0, glanceTokens: 0 }))).toBe('no cost');
  });

  it('says in one line what it did', () => {
    expect(didWords(pass())).toBe('Glanced at the board');
    expect(didWords(pass({ stage: 'look' }))).toBe('Glanced, then read tickets closer');
    expect(didWords(pass({ outcome: null, stage: 'glance' }))).toBe('Glancing at the board');
  });

  it('lays a row out in phrases', () => {
    expect(passRowWords(pass(), NOW)).toEqual({
      when: '30 minutes ago',
      woke: 'HA-1 moved to In Review',
      outcome: 'Done',
      cost: '$0.0042, 1200 tokens',
      did: 'Glanced at the board',
    });
  });
});

describe('timeline', () => {
  const look = (over: Partial<PartLook>): PartLook => ({ id: 1, firstAt: ago(100), lastAt: ago(40), looks: 312, ...over });

  it('puts passes by when they were made and quiet stretches by their last look, newest first', () => {
    const t = timeline([pass({ id: 1, createdAt: ago(60) }), pass({ id: 2, createdAt: ago(10) })], [look({ id: 7, lastAt: ago(30) })]);
    expect(t.map((e) => (e.kind === 'pass' ? `pass${e.pass.id}` : `look${e.look.id}`))).toEqual(['pass2', 'look7', 'pass1']);
  });

  it('says a quiet stretch in one line', () => {
    expect(quietWords({ looks: 312 })).toBe('Looked 312 times, nothing changed');
    expect(quietWords({ looks: 1 })).toBe('Looked 1 time, nothing changed');
  });
});

describe('what waits on you', () => {
  const item = (n: number): WaitingItem => ({
    kind: 'review', key: `HA-${n}`, projectKey: 'HA', title: 't', do: 'd', why: 'w', since: ago(5), minutes: 3,
    holds: 4, frees: 2, clearedBy: 'person', also: [], findingId: null,
  });

  it('shows the first five and says what an item holds and frees', () => {
    expect(waitingShown([1, 2, 3, 4, 5, 6, 7].map(item)).map((i) => i.key)).toEqual(['HA-1', 'HA-2', 'HA-3', 'HA-4', 'HA-5']);
    expect(holdsWords(item(1))).toBe('Holds 4 tickets, frees 2');
    expect(holdsWords({ holds: 1, frees: 0 })).toBe('Holds 1 ticket, frees 0');
  });
});

describe('the notebook', () => {
  const thread = (over: Record<string, unknown> = {}) => ({
    id: 1, subject: 'HA-1', watching: 'the build', expects: 'green', lookAt: '2026-12-24T13:00:00Z', corrected: false, ...over,
  });

  it('names a thread by its ticket or its thing, and says when it looks again and who corrected it', () => {
    expect(threadSubject({ ticket: 'HA-1', thing: null })).toBe('HA-1');
    expect(threadSubject({ ticket: null, thing: 'the backup' })).toBe('the backup');
    expect(lookAtWords(ago(-12), NOW)).toBe('Looks again in 12 minutes');
    expect(lookAtWords(ago(-180), NOW)).toBe('Looks again in 3 hours');
    expect(lookAtWords(ago(5), NOW)).toBe('Due to look again now');
    expect(correctedWords({ correctedBy: 'Ada' })).toBe('Corrected by Ada');
    expect(correctedWords({ correctedBy: null })).toBeNull();
  });

  it('reads a notebook, and says null where it was not kept', () => {
    expect(parseNotebook(JSON.stringify([thread()]))).toEqual([thread()]);
    for (const bad of ['', '   ', '{', 'null', '{"id":1}', '[1]', '[{"subject":"x"}]', null, undefined]) {
      expect(parseNotebook(bad as string | null | undefined), String(bad)).toBeNull();
    }
  });

  it('marks new, changed, gone and the same, matching by id', () => {
    const before = JSON.stringify([thread({ id: 1 }), thread({ id: 2, watching: 'old' }), thread({ id: 3 })]);
    const after = JSON.stringify([thread({ id: 1 }), thread({ id: 2, watching: 'new' }), thread({ id: 4 })]);
    const rows = notebookDiff(before, after);
    expect(rows?.map((r) => [r.thread.id, r.change])).toEqual([[1, 'same'], [2, 'changed'], [4, 'new'], [3, 'gone']]);
    expect(rows?.[1].before?.watching).toBe('old');
  });

  it('marks a correction as a change', () => {
    const rows = notebookDiff(JSON.stringify([thread()]), JSON.stringify([thread({ corrected: true })]));
    expect(rows?.[0].change).toBe('changed');
  });

  it('is null when either side was not kept', () => {
    expect(notebookDiff('', '[]')).toBeNull();
    expect(notebookDiff('[]', null)).toBeNull();
    expect(notebookDiff('[]', 'nope')).toBeNull();
    expect(notebookDiff('[]', '[]')).toEqual([]);
  });
});

describe('what a pass said and did', () => {
  it('reads what it said, proposed and read, and says null where the text is not that', () => {
    expect(parseSay('[{"text":"hello","ticket":"HA-1"},{"text":"x"}]')).toEqual([
      { text: 'hello', ticket: 'HA-1' },
      { text: 'x', ticket: null },
    ]);
    expect(parseSay('not json')).toBeNull();
    expect(parseSay('[{"nope":1}]')).toBeNull();
    expect(parseProposals('[{"kind":"move","ticket":"HA-1","reason":"r"}]')).toEqual([{ kind: 'move', ticket: 'HA-1', reason: 'r' }]);
    expect(parseProposals('{')).toBeNull();
    expect(parseRead('["HA-1","HA-2"]')).toEqual(['HA-1', 'HA-2']);
    expect(parseRead('[1]')).toBeNull();
  });

  it('counts what it did in a sentence', () => {
    expect(didDetailWords({ say: '[{"text":"a"}]', proposals: '[]', read: '["HA-1"]' })).toBe('Said 1 thing, proposed nothing, read 1 ticket in full');
    expect(didDetailWords({ say: 'x', proposals: 'y', read: null })).toBe('Said something, proposed something');
    expect(didDetailWords({ say: null, proposals: '', read: null })).toBe('Said nothing, proposed nothing');
  });
});

describe('the narrowed caller and the stopped row', () => {
  it('covers the whole board for an unnarrowed caller, as the goose’s runs do', () => {
    expect(staiffCoversWholeBoard(null)).toBe(true);
    expect(staiffCoversWholeBoard({ scope: { mode: 'all' } } as never)).toBe(true);
    expect(staiffCoversWholeBoard({ scope: { mode: 'some' } } as never)).toBe(false);
  });

  it('says a reason as a sentence, however the server cased it', () => {
    expect(whySentence('its runner is gone')).toBe('Its runner is gone.');
    expect(whySentence('Already a sentence.')).toBe('Already a sentence.');
    expect(whySentence('  ')).toBe('');
    expect(whySentence(null)).toBe('');
  });

  it('says in the attention panel that it has stopped and why', () => {
    const state = { on: true, stopped: true, why: 'Its runner is gone.', lastLookAt: null, lastPassAt: null };
    expect(staiffStoppedWords(state)).toBe('The Chief of Staiff has stopped. Its runner is gone.');
    expect(staiffStoppedWords({ ...state, why: null })).toBe('The Chief of Staiff has stopped.');
  });
});
