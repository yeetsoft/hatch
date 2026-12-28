import { describe, expect, it } from 'vitest';
import {
  askedWords,
  countsWords,
  droppedLines,
  endedWords,
  expiresWords,
  levelChoices,
  levelSetWords,
  levelWords,
  noUndoWords,
  pressRefusal,
  refusalEnded,
  correctedWords,
  costWords,
  didDetailWords,
  didWords,
  dollarWords,
  deleteThreadQuestion,
  holdsWords,
  lookAtInput,
  lookAtWords,
  notebookDiff,
  outcomeWords,
  parseNotebook,
  parseProposals,
  parseRead,
  parseSay,
  passRowWords,
  quietWords,
  runnerChoices,
  settingsChanged,
  settingsDraft,
  settingsLines,
  settingsProblem,
  settingsRequest,
  staiffCoversWholeBoard,
  staiffTop,
  threadDraft,
  threadPatch,
  threadSaveable,
  threadSubject,
  timeline,
  wakeWords,
  waitingShown,
  barPercent,
  openWaits,
  openWaitsWords,
  shareWords,
  waitedHoursWords,
  weekWords,
} from './staiff';
import { staiffStoppedWords, whySentence } from './attention';
import { agoWords } from './goose';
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

  it('says why the runner takes no passes where it cannot, and gave a reason', () => {
    const top = staiffTop(part({ runnerTakes: { state: 'cannot', why: 'its agent runs with no tools' } }), NOW);
    expect(top?.lines).toEqual([
      'Runner main-runner',
      'no passes: its agent runs with no tools',
      'Last pass 30 minutes ago',
      'Last look 2 minutes ago',
    ]);
  });

  it('says nothing beside the runner where it cannot take passes but gave no reason', () => {
    const top = staiffTop(part({ runnerTakes: { state: 'cannot', why: null } }), NOW);
    expect(top?.lines).toEqual(['Runner main-runner', 'Last pass 30 minutes ago', 'Last look 2 minutes ago']);
  });

  it('says the runner-page sentence where it has never said whether it takes passes', () => {
    const top = staiffTop(part({ runnerTakes: { state: 'too-old' } }), NOW);
    expect(top?.lines).toEqual([
      'Runner main-runner',
      'named for the part, but too old to take a pass',
      'Last pass 30 minutes ago',
      'Last look 2 minutes ago',
    ]);
  });

  it('says nothing beside the runner where it takes passes', () => {
    const top = staiffTop(part({ runnerTakes: { state: 'takes' } }), NOW);
    expect(top?.lines).toEqual(['Runner main-runner', 'Last pass 30 minutes ago', 'Last look 2 minutes ago']);
  });

  it('says nothing beside the runner where it is away', () => {
    const top = staiffTop(part({ runnerTakes: { state: 'away' } }), NOW);
    expect(top?.lines).toEqual(['Runner main-runner', 'Last pass 30 minutes ago', 'Last look 2 minutes ago']);
  });

  it('names no runner where the board has none to name, as when its key is gone', () => {
    const top = staiffTop(
      part({ runner: null, runnerTakes: { state: 'cannot', why: 'its agent runs with no tools' } }, { stopped: true, why: 'its runner is gone' }),
      NOW,
    );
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

describe('a thread corrected in place', () => {
  const thread = { watching: 'HA-1 in review', expects: 'it merges', lookAt: '2026-12-24T12:07:00Z', ticket: 'HA-1', thing: null };

  it('sends only what changed, so a look-again time left alone is not sent', () => {
    const draft = threadDraft(thread);
    expect(threadPatch(thread, { ...draft, watching: 'HA-1 is green' })).toEqual({ watching: 'HA-1 is green' });
    expect(threadPatch(thread, { ...draft, expects: 'a person reviews it' })).toEqual({ expects: 'a person reviews it' });
  });

  it('makes no call when nothing changed, whitespace aside', () => {
    const draft = threadDraft(thread);
    expect(threadPatch(thread, draft)).toBeNull();
    expect(threadPatch(thread, { ...draft, watching: '  HA-1 in review ' })).toBeNull();
  });

  it('sends a changed look-again time as an instant', () => {
    const draft = { ...threadDraft(thread), lookAt: '2026-12-25T09:30' };
    expect(threadPatch(thread, draft)).toEqual({ lookAt: new Date('2026-12-25T09:30').toISOString() });
  });

  it('builds the look-again value for a datetime-local box in the reader’s zone', () => {
    const at = '2026-12-24T12:07:00Z';
    const local = new Date(at);
    const pad = (n: number) => String(n).padStart(2, '0');
    expect(lookAtInput(at)).toBe(
      `${local.getFullYear()}-${pad(local.getMonth() + 1)}-${pad(local.getDate())}T${pad(local.getHours())}:${pad(local.getMinutes())}`,
    );
    expect(lookAtInput('nonsense')).toBe('');
  });

  it('cannot be saved with an empty look-again time', () => {
    const draft = threadDraft(thread);
    expect(threadSaveable(draft)).toBe(true);
    expect(threadSaveable({ ...draft, lookAt: '' })).toBe(false);
    expect(threadPatch(thread, { ...draft, lookAt: '' })).toBeNull();
  });

  it('asks before deleting, naming the thread', () => {
    expect(deleteThreadQuestion(thread)).toContain('HA-1');
    expect(deleteThreadQuestion({ ticket: null, thing: 'the nightly build' })).toContain('the nightly build');
  });
});

describe('the settings form', () => {
  it('starts from the part as it stands', () => {
    expect(settingsDraft(part())).toEqual({
      runner: 'main-runner', glanceModel: 'haiku', lookModel: 'sonnet', gapMinutes: '15', passesPerDay: '48',
    });
    expect(settingsDraft(part({ runner: null, glanceModel: null, lookModel: null }))).toMatchObject({
      runner: '', glanceModel: '', lookModel: '',
    });
  });

  it('sends an empty text or number as null', () => {
    expect(settingsRequest({ runner: '', glanceModel: ' ', lookModel: '', gapMinutes: '', passesPerDay: '' })).toEqual({
      runner: null, glanceModel: null, lookModel: null, gapMinutes: null, passesPerDay: null,
    });
    expect(settingsRequest({ runner: ' r ', glanceModel: 'h', lookModel: 's', gapMinutes: '30', passesPerDay: '3' })).toEqual({
      runner: 'r', glanceModel: 'h', lookModel: 's', gapMinutes: 30, passesPerDay: 3,
    });
  });

  it('knows when it differs from the part, and when a number is not whole', () => {
    const p = part();
    expect(settingsChanged(p, settingsDraft(p))).toBe(false);
    expect(settingsChanged(p, { ...settingsDraft(p), passesPerDay: '3' })).toBe(true);
    expect(settingsProblem(settingsDraft(p))).toBeNull();
    expect(settingsProblem({ ...settingsDraft(p), gapMinutes: '1.5' })).toMatch(/whole number/);
  });

  it('offers no runner, the live ones, and the part’s own when it is not live, so a save never switches it off', () => {
    expect(runnerChoices([{ name: 'a' }, { name: 'b' }], 'a').map((c) => c.value)).toEqual(['', 'a', 'b']);
    expect(runnerChoices([{ name: 'a' }], 'gone').map((c) => c.value)).toEqual(['', 'a', 'gone']);
    expect(runnerChoices([], null)).toEqual([{ value: '', label: 'No runner' }]);
  });

  it('says the settings as text for a caller who cannot change them', () => {
    expect(settingsLines(part())).toEqual([
      'Runner: main-runner',
      'Glance model: haiku',
      'Look model: sonnet',
      'Shortest gap: 15 minutes',
      'Most passes in a day: 48',
    ]);
    expect(settingsLines(part({ runner: null, state: { on: false, stopped: false, why: null, lastLookAt: null, lastPassAt: null } }))[0]).toMatch(/off/);
    expect(settingsLines(part({ runner: null }))[0]).toBe('Runner: a key that is gone');
    expect(settingsLines(part({ gapMinutes: 1 }))[3]).toBe('Shortest gap: 1 minute');
  });

  it('says who asked for a look and how long ago, only while an ask waits', () => {
    expect(askedWords(part(), NOW)).toBeNull();
    expect(askedWords(part({ askedAt: ago(2), askedBy: 'Ada' }), NOW)).toBe(`Ada asked for a look ${agoWords(ago(2), NOW)}`);
    expect(askedWords(part({ askedAt: ago(2), askedBy: null }), NOW)).toMatch(/^Someone asked/);
  });
});

describe('hours waited, week by week', () => {
  const now = new Date('2026-01-21T12:00:00Z');
  const item = (key: string | null, since: string, tickets?: WaitingItem['tickets']): WaitingItem => ({
    kind: 'review',
    key,
    projectKey: null,
    title: 'a',
    do: 'b',
    why: 'c',
    since,
    minutes: 1,
    holds: 1,
    frees: 1,
    clearedBy: 'person',
    also: [],
    findingId: null,
    tickets,
  });

  it('names a week by the day it began in UTC', () => {
    expect(weekWords('2026-01-05T00:00:00Z')).toBe('5 Jan');
    expect(weekWords('2026-12-28T00:00:00+00:00')).toBe('28 Dec');
  });

  it('writes hours to one place and a share as a whole percent', () => {
    expect(waitedHoursWords(0)).toBe('0 h');
    expect(waitedHoursWords(41.46)).toBe('41.5 h');
    expect(shareWords(0.333)).toBe('33%');
  });

  it('draws the longest week full, and none where no week waited', () => {
    expect(barPercent({ personHours: 5 }, [{ personHours: 5 }, { personHours: 20 }])).toBe(25);
    expect(barPercent({ personHours: 0 }, [{ personHours: 0 }])).toBe(0);
  });

  it('sums the open tickets, each ticket of a grouped item for itself, and leaves out what has no ticket', () => {
    const grouped = item('AA-2', '2026-01-21T08:00:00Z', [
      { key: 'AA-2', title: 'a', do: 'b', minutes: 1, since: '2026-01-21T08:00:00Z' },
      { key: 'AA-3', title: 'a', do: 'b', minutes: 1, since: '2026-01-21T10:00:00Z' },
    ]);
    const items = [item('AA-1', '2026-01-21T11:00:00Z'), grouped, item(null, '2026-01-01T00:00:00Z')];

    expect(openWaits(items, now)).toEqual({ tickets: 3, hours: 7 });
    expect(openWaitsWords(items, now)).toBe(
      '3 tickets on the waiting list are still waiting, 7 h so far. They are not in the chart.',
    );
  });

  it('says one ticket in the singular, and none plainly', () => {
    expect(openWaitsWords([item('AA-1', '2026-01-21T10:00:00Z')], now)).toBe(
      '1 ticket on the waiting list is still waiting, 2 h so far. It is not in the chart.',
    );
    expect(openWaitsWords([], now)).toBe('No ticket is on the waiting list now.');
  });
});

describe('what it may do', () => {
  const NOW = new Date('2026-12-24T12:00:00Z');
  const proposal = (over: Record<string, unknown> = {}) => ({
    id: 1, kind: 'set-human-work', words: 'Set as human work', ticket: 'HA-1', title: 'T', sentence: 'Set HA-1 as human work',
    reason: 'because', forPerson: null, state: 'open', createdAt: '2026-12-24T11:00:00Z', expiresAt: null, endedAt: null,
    endedBy: null, endedWhy: null, ...over,
  });

  it('says what each level lets the part do', () => {
    for (const level of ['say', 'propose', 'do-and-report', 'do']) expect(levelWords(level)).not.toBe(level);
    expect(levelWords('odd')).toBe('odd');
  });

  it('reads the server’s counts out as they came', () => {
    expect(countsWords({ pressed: 3, refused: 1, ranOut: 0, doneAlone: 2, undone: 4 })).toBe(
      'Pressed 3, refused 1, ran out 0, done alone 2, undone 4',
    );
  });

  it('says who set a level and when, or that none was set', () => {
    expect(levelSetWords({ setBy: 'Ada', setAt: '2026-12-24T09:00:00Z', level: 'do' }, NOW)).toBe('Set by Ada 3 hours ago');
    expect(levelSetWords({ setBy: null, setAt: null, level: 'propose' }, NOW)).toBe('Not set, so it reads propose');
  });

  it('offers a kind with an undo every level, and one with none nothing above propose', () => {
    expect(levelChoices({ undoable: true, level: 'propose' })).toEqual(['say', 'propose', 'do-and-report', 'do']);
    expect(levelChoices({ undoable: false, level: 'propose' })).toEqual(['say', 'propose']);
    // A level it already stands at is never dropped from the list.
    expect(levelChoices({ undoable: false, level: 'do' })).toEqual(['say', 'propose', 'do']);
  });

  it('says why a kind with no undo stops at propose, and nothing for one that has an undo', () => {
    expect(noUndoWords({ undoable: false, words: 'Close it' })).toBe('Close it has no undo, so it stays at propose or below.');
    expect(noUndoWords({ undoable: true, words: 'Close it' })).toBeNull();
  });

  it('says when an open proposal runs out', () => {
    expect(expiresWords(null, NOW)).toBe('Does not run out');
    expect(expiresWords('2026-12-24T12:20:00Z', NOW)).toBe('Runs out in 20 minutes');
    expect(expiresWords('2026-12-24T17:00:00Z', NOW)).toBe('Runs out in 5 hours');
    expect(expiresWords('2026-12-27T12:00:00Z', NOW)).toBe('Runs out in 3 days');
    expect(expiresWords('2026-12-24T11:00:00Z', NOW)).toBe('Has run out');
  });

  it('says how a proposal ended', () => {
    expect(endedWords(proposal({ state: 'pressed', endedBy: 'Ann' }))).toBe('Done by Ann.');
    expect(endedWords(proposal({ state: 'declined', endedBy: 'Ann' }))).toBe('Said no by Ann.');
    expect(endedWords(proposal({ state: 'undone', endedBy: 'Ann' }))).toBe('Put back by Ann.');
    expect(endedWords(proposal({ state: 'stale', endedWhy: 'the ticket moved' }))).toBe('the ticket moved');
    expect(endedWords(proposal({ state: 'expired' }))).toBe('It ran out.');
  });

  it('reads the sentence and the state of a refused press from the error’s body', () => {
    const stale = Object.assign(new Error('POST failed: 409'), {
      status: 409,
      body: { done: false, why: 'the ticket has moved', proposal: proposal({ state: 'stale' }) },
    });
    const refusal = pressRefusal(stale);
    expect(refusal.sentence).toBe('the ticket has moved');
    expect(refusal.proposal?.state).toBe('stale');
    expect(refusalEnded(refusal, 'open')).toBe(true);

    const forbidden = Object.assign(new Error('POST failed: 403'), {
      body: { done: false, why: 'you may not do this', proposal: proposal() },
    });
    expect(pressRefusal(forbidden).sentence).toBe('you may not do this');
    expect(refusalEnded(pressRefusal(forbidden), 'open')).toBe(false);
  });

  it('falls back to the error’s message where the body is not a press', () => {
    for (const body of [undefined, 'nope', { why: 'x' }, { proposal: null }]) {
      const r = pressRefusal(Object.assign(new Error('no such proposal'), { body }));
      expect(r).toEqual({ sentence: 'no such proposal', proposal: null });
      expect(refusalEnded(r, 'open')).toBe(false);
    }
    expect(pressRefusal('plain').sentence).toBe('plain');
  });

  it('reads a pass’s dropped list one line each, and nothing from any other reason', () => {
    expect(droppedLines('dropped: a on HA-1: already proposed; b on HA-2: no such ticket')).toEqual([
      'a on HA-1: already proposed',
      'b on HA-2: no such ticket',
    ]);
    expect(droppedLines('it broke a rule')).toEqual([]);
    expect(droppedLines(null)).toEqual([]);
    expect(droppedLines('dropped: ')).toEqual([]);
  });
});
