import { describe, expect, it } from 'vitest';
import {
  canSplit,
  hasTick,
  isTicked,
  notNowAsk,
  oldestOpenQuestion,
  pressOff,
  pressOffSentence,
  readParams,
  splitConfirmation,
  splitHeading,
  splitPressWord,
  splitRequest,
  splitSentence,
  splitSides,
  ticksSignature,
  toggled,
} from './split';
import { todayUtc } from './parkedWords';
import type { Ticks } from './split';
import type { SplitPlan, SplitResult, SplitTicket, Status } from '../types';

const ticket = (key: string, over: Partial<SplitTicket> = {}): SplitTicket => ({
  key,
  type: 'story',
  title: `${key} title`,
  parentKey: 'AER-12',
  status: 'In Progress',
  waitsOn: null,
  ...over,
});

const plan = (over: Partial<SplitPlan> = {}): SplitPlan => ({
  key: 'AER-12',
  moves: [],
  cuts: [],
  stays: [],
  done: 0,
  elsewhere: [],
  waitOnEpic: [],
  stuck: [],
  hidden: 0,
  whole: false,
  title: 'Saved cards, part 2',
  closes: null,
  refusal: null,
  stamp: 's1',
  ...over,
});

const ticks = (blocked: string[] = [], off: string[] = []): Ticks => ({ blocked: new Set(blocked), off: new Set(off) });

describe('the words', () => {
  it('heads the dialog with the epic, wherever it was opened', () => {
    expect(splitHeading('AER-12')).toBe('Split AER-12 at its blocker');
  });

  it('names no ticket before the first read has said which epic it is', () => {
    expect(splitHeading(null)).toBe('Split at its blocker');
  });

  it('presses Split and park, or Park it whole where nothing would stay', () => {
    expect(splitPressWord(plan())).toBe('Split and park');
    expect(splitPressWord(null)).toBe('Split and park');
    expect(splitPressWord(plan({ whole: true }))).toBe('Park it whole');
  });

  it('says the split, and says the whole case shorter', () => {
    const result: SplitResult = { key: 'AER-12', newKey: 'AER-40', title: 'T', moved: [], second: [], questionId: null, whole: false };
    expect(splitSentence(result)).toBe('AER-12 split. AER-40 is parked.');
    expect(splitSentence({ ...result, newKey: 'AER-12', whole: true })).toBe('AER-12 is parked.');
  });

  it('raises the chicklet about the epic the work moved to', () => {
    const result: SplitResult = { key: 'AER-12', newKey: 'AER-40', title: 'Part 2', moved: [], second: [], questionId: null, whole: false };
    expect(splitConfirmation(result)).toEqual({ issueKey: 'AER-40', title: 'Part 2', note: 'AER-12 split. AER-40 is parked.' });
  });
});

describe('Split is offered', () => {
  const column = (over: Partial<Status> = {}) => ({ id: 1, name: 'To Do', isTerminal: false, isDeferred: false, ...over }) as Status;

  it('on an open epic, on an open ticket the board calls stuck, and on one with nothing under it', () => {
    expect(canSplit('epic', column(), null, true)).toBe(true);
    expect(canSplit('story', column(), 'A person has to answer.', true)).toBe(true);
    expect(canSplit('story', column(), null, false)).toBe(true);
    expect(canSplit('story', column(), null, true)).toBe(false);
    expect(canSplit('story', column(), undefined, true)).toBe(false);
  });

  it('on nothing that has stopped or been parked', () => {
    expect(canSplit('epic', column({ isTerminal: true }), null, false)).toBe(false);
    expect(canSplit('epic', column({ isDeferred: true }), 'x', false)).toBe(false);
    expect(canSplit('epic', undefined, null, false)).toBe(false);
  });
});

describe('the two sides', () => {
  it('shows a story cut in two once on each side, ahead of its own tickets', () => {
    const p = plan({
      moves: [ticket('AER-20'), ticket('AER-22', { parentKey: 'AER-21', waitsOn: 'AER-20' })],
      stays: [ticket('AER-23', { parentKey: 'AER-21' }), ticket('AER-19')],
      cuts: [{ key: 'AER-21', title: 'Cut story', goes: ['AER-22'], stays: ['AER-23'] }],
    });

    const sides = splitSides(p);

    expect(sides.goes.map((r) => (r.kind === 'cut' ? `cut ${r.cut.key}` : r.ticket.key))).toEqual(['AER-20', 'cut AER-21', 'AER-22']);
    expect(sides.stays.map((r) => (r.kind === 'cut' ? `cut ${r.cut.key}` : r.ticket.key))).toEqual(['cut AER-21', 'AER-23', 'AER-19']);
  });

  it('puts a cut story with no ticket of its own on a side last, rather than dropping it', () => {
    const p = plan({ moves: [], cuts: [{ key: 'AER-21', title: 'c', goes: ['AER-30'], stays: [] }] });

    expect(splitSides(p).goes.map((r) => r.kind)).toEqual(['cut']);
    expect(splitSides(p).stays).toEqual([]);
  });

  it('gives a tick to every open row, and none to one in a deferred column', () => {
    const deferred = new Set(['Dreams']);

    expect(hasTick(ticket('AER-1'), deferred)).toBe(true);
    expect(hasTick(ticket('AER-2', { status: 'Dreams' }), deferred)).toBe(false);
  });
});

describe('ticking', () => {
  it('sends the ticked less the unticked as blocked, and the unticked as staying', () => {
    expect(readParams(ticks(['A', 'B'], ['B', 'C']))).toEqual({ blocked: ['A'], stays: ['B', 'C'] });
  });

  it('draws a ticket ticked where it moves, or was just ticked, and not once unticked', () => {
    const p = plan({ moves: [ticket('A')], stays: [ticket('B')] });

    expect(isTicked('A', p, ticks())).toBe(true);
    expect(isTicked('B', p, ticks())).toBe(false);
    expect(isTicked('B', p, ticks(['B']))).toBe(true);
    expect(isTicked('A', p, ticks([], ['A']))).toBe(false);
  });

  it('draws a follower ticked again at once, though a refused plan left it out', () => {
    const refused = plan({ moves: [ticket('A')], stays: [] });
    const followed = new Map([['F', 'A']]);

    expect(isTicked('F', refused, ticks(['A']), followed)).toBe(true);
    expect(isTicked('F', refused, ticks(['A'], ['F']), followed)).toBe(false);
    expect(isTicked('F', refused, ticks(['A'], ['A']), followed)).toBe(false);

    const back = toggled(ticks(['A'], ['F']), 'F', refused, followed);
    expect(back.ticks.blocked.has('F')).toBe(false);
    expect(isTicked('F', refused, back.ticks, back.followed)).toBe(true);
  });

  it('ticks a stayer into blocked, and unticks a mover into off', () => {
    const p = plan({ moves: [ticket('A')], stays: [ticket('B')] });

    expect(toggled(ticks(), 'B', p, new Map()).ticks.blocked.has('B')).toBe(true);
    expect([...toggled(ticks(['A']), 'A', p, new Map()).ticks.off]).toEqual(['A']);
  });

  it('does not block a follower on its own when its ticket still moves', () => {
    const p = plan({ moves: [ticket('A'), ticket('F', { waitsOn: 'A' })] });
    const off = toggled(ticks(['A']), 'F', p, new Map());
    expect(off.followed.get('F')).toBe('A');

    const on = toggled(off.ticks, 'F', p, off.followed);

    expect(on.ticks.off.has('F')).toBe(false);
    expect(on.ticks.blocked.has('F')).toBe(false);
  });

  it('blocks a follower on its own once what it followed no longer moves', () => {
    const p = plan({ moves: [ticket('F', { waitsOn: 'A' })] });
    const followed = new Map([['F', 'A']]);

    const on = toggled(ticks([], ['F']), 'F', p, followed);

    expect(on.ticks.blocked.has('F')).toBe(true);
  });

  it('knows ticks by what they would ask, whatever order they were made in', () => {
    expect(ticksSignature(ticks(['A', 'B']))).toBe(ticksSignature(ticks(['B', 'A'])));
    expect(ticksSignature(ticks(['A']))).not.toBe(ticksSignature(ticks(['A'], ['A'])));
  });
});

describe('when the press is off', () => {
  const ready = { plan: plan({ moves: [ticket('A')] }), current: true, busy: false, titleBlank: false, question: 'Is it approved?', day: '' };

  it('is on for a plan that reads right', () => {
    expect(pressOff(ready)).toBeNull();
  });

  it('is off with no plan yet for the ticks shown', () => {
    expect(pressOff({ ...ready, plan: null })).toBe('reading');
    expect(pressOff({ ...ready, current: false })).toBe('reading');
  });

  it('is off on a refusal, whatever else is right', () => {
    expect(pressOff({ ...ready, plan: plan({ moves: [ticket('A')], refusal: 'F waits on A.' }) })).toBe('refused');
  });

  it('is off while a press is on its way, and for a title typed blank', () => {
    expect(pressOff({ ...ready, busy: true })).toBe('busy');
    expect(pressOff({ ...ready, titleBlank: true })).toBe('title');
  });

  it('is off with nothing ticked, and says to tick a ticket', () => {
    const none = pressOff({ ...ready, plan: plan() });

    expect(none).toBe('tick');
    expect(pressOffSentence(none)).toBe('Tick a ticket to move.');
  });

  it('is off with no question, unless the epic is parked whole', () => {
    expect(pressOff({ ...ready, question: '   ' })).toBe('question');
    expect(pressOff({ ...ready, plan: plan({ whole: true, title: null }), question: '' })).toBeNull();
  });
});

describe('when the press is off for the day', () => {
  const ready = { plan: plan({ moves: [ticket('A')] }), current: true, busy: false, titleBlank: false, question: 'Is it approved?', day: '' };
  const later = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);

  it('is on for no day, today and a later day', () => {
    expect(pressOff(ready)).toBeNull();
    expect(pressOff({ ...ready, day: todayUtc() })).toBeNull();
    expect(pressOff({ ...ready, day: later(3) })).toBeNull();
  });

  it('is off for a day before today, and says to pick today or later', () => {
    const off = pressOff({ ...ready, day: later(-1) });

    expect(off).toBe('day');
    expect(pressOffSentence(off)).toBe('Pick today or a later day.');
  });

  it('is off for a whole epic with a day and no question, and says what it needs', () => {
    const whole = plan({ whole: true, title: null });
    const off = pressOff({ ...ready, plan: whole, question: '  ', day: later(3) });

    expect(off).toBe('dayNeedsQuestion');
    expect(pressOffSentence(off)).toBe('A day to look again needs what it is waiting for.');
    expect(pressOff({ ...ready, plan: whole, question: 'Which rules?', day: later(3) })).toBeNull();
    expect(pressOff({ ...ready, plan: whole, question: '', day: '' })).toBeNull();
  });
});

describe('the request', () => {
  const base = {
    plan: plan({ moves: [ticket('A'), ticket('B')], waitOnEpic: [{ key: 'X-1', title: 'x', waitsOn: 'AER-12' }, { key: 'X-2', title: 'y', waitsOn: 'AER-12' }] }),
    ticks: ticks(['A'], ['C']),
    words: 'Has it been approved?',
    question: { id: 7, issueKey: 'A', body: 'Has it been approved?' },
    title: null,
    notWaiting: new Set<string>(),
    day: '',
  };

  it('sends the day only where one was chosen', () => {
    expect(splitRequest(base)).not.toHaveProperty('lookAgainOn');
    expect(splitRequest({ ...base, day: '2027-01-03' }).lookAgainOn).toBe('2027-01-03');
  });

  it('sends what was ticked and unticked, the stamp it saw, and none of what it did not type', () => {
    expect(splitRequest(base)).toEqual({
      blocked: ['A'],
      stays: ['C'],
      stamp: 's1',
      notWaiting: [],
      whole: false,
      questionId: 7,
    });
  });

  it('names the question it left as it was, on a ticket that still moves', () => {
    const request = splitRequest(base);

    expect(request.questionId).toBe(7);
    expect(request.question).toBeUndefined();
  });

  it('names the question on the epic itself', () => {
    const request = splitRequest({ ...base, question: { id: 3, issueKey: 'AER-12', body: base.words } });

    expect(request.questionId).toBe(3);
  });

  it('sends changed words as a new question, never both', () => {
    const request = splitRequest({ ...base, words: 'Has legal approved it?' });

    expect(request.question).toBe('Has legal approved it?');
    expect(request.questionId).toBeUndefined();
  });

  it('sends the words as a question where the question’s ticket no longer moves', () => {
    const request = splitRequest({ ...base, question: { id: 7, issueKey: 'GONE-1', body: base.words } });

    expect(request.question).toBe(base.words);
    expect(request.questionId).toBeUndefined();
  });

  it('sends the title only where it was typed', () => {
    expect(splitRequest(base).title).toBeUndefined();
    expect(splitRequest({ ...base, title: ' Saved cards ' }).title).toBe('Saved cards');
  });

  it('sends the unticked tickets that wait on the epic as not waiting', () => {
    expect(splitRequest({ ...base, notWaiting: new Set(['X-2', 'GONE']) }).notWaiting).toEqual(['X-2']);
  });

  it('sends no question for a whole park with none typed, and no title', () => {
    const request = splitRequest({ ...base, plan: plan({ whole: true, title: null }), words: '', question: null, title: 'typed' });

    expect(request.whole).toBe(true);
    expect(request.questionId).toBeUndefined();
    expect(request.question).toBeUndefined();
    expect(request.title).toBeUndefined();
  });
});

describe('the oldest open question', () => {
  const q = (id: number, askedAt: string, lookBack = false) => ({ id, askedAt, lookBack });

  it('is the oldest asked, never a look back', () => {
    expect(oldestOpenQuestion([q(2, '2026-12-02'), q(1, '2026-12-01', true), q(3, '2026-12-03')])?.id).toBe(2);
  });

  it('is null where there is none', () => {
    expect(oldestOpenQuestion([])).toBeNull();
    expect(oldestOpenQuestion([q(1, '2026-12-01', true)])).toBeNull();
  });
});

describe('Not now beside a question', () => {
  it('opens on the question\'s own ticket with the question to start from, and nothing else of it', () => {
    const asked = { id: 7, body: 'Which?', author: 'runner' };

    expect(notNowAsk('HA-2', asked)).toEqual({ key: 'HA-2', question: { id: 7, issueKey: 'HA-2', body: 'Which?' } });
  });
});
