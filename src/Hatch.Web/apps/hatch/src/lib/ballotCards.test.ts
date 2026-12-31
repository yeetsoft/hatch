import { describe, expect, it } from 'vitest';
import { cardQueue, holdsWords, keepOption, optionsRecommendedFirst, outcomeWords, programAnswer, relativeWords, rootOf, settledWords, settleWords, shownCard, thenWords, timeOfDay } from './ballotCards';
import type { BallotNode, BallotQuestion, Comment, Question, QuestionSettle } from '../types';

const ask = (id: number): BallotQuestion => ({
  question: {
    id,
    issueKey: 'PRJ-1',
    issueTitle: 'A task',
    body: 'Which?',
    askedBy: 'a-runner',
    askedAt: '2026-01-10T09:00:00Z',
    options: null,
    answers: [],
    level: 'hold',
    lookBack: false,
  },
  holds: 1,
  pictures: [],
  wentAheadOn: null,
  issueStatus: null,
  closedAt: null,
  merged: null,
  landings: null,
  split: null,
});

const ids = (qs: BallotQuestion[]) => qs.map((q) => q.question.id);

describe('shownCard', () => {
  it('is the first of the queue when none is held', () => {
    expect(shownCard([ask(1), ask(2)], null)?.question.id).toBe(1);
    expect(shownCard([], null)).toBeNull();
  });

  it('keeps a held card the server no longer lists', () => {
    expect(shownCard([ask(2)], ask(1))?.question.id).toBe(1);
    expect(shownCard([], ask(1))?.question.id).toBe(1);
  });

  it('draws a held card the server still lists from what it says now', () => {
    const now = { ...ask(1), holds: 5 };
    expect(shownCard([ask(2), now], ask(1))).toBe(now);
  });
});

const node = (key: string, children: BallotNode[] = []): BallotNode => ({
  key,
  projectKey: 'PRJ',
  type: 'epic',
  title: key,
  excerpt: '',
  isTerminal: false,
  children,
  questions: [],
  pictures: [],
});

describe('cardQueue', () => {
  const all = [ask(1), ask(2), ask(3), ask(4)];

  it('is the server order when nothing is skipped', () => {
    expect(ids(cardQueue(all, []))).toEqual([1, 2, 3, 4]);
  });

  it('puts one skipped question after the last', () => {
    expect(ids(cardQueue(all, [1]))).toEqual([2, 3, 4, 1]);
  });

  it('puts two skipped questions last, in the order they were skipped', () => {
    expect(ids(cardQueue(all, [3, 1]))).toEqual([2, 4, 3, 1]);
  });

  it('drops a skipped id the server no longer lists', () => {
    expect(ids(cardQueue(all, [9, 2]))).toEqual([1, 3, 4, 2]);
  });
});

describe('rootOf', () => {
  const roots = [node('PRJ-1', [node('PRJ-2', [node('PRJ-3')])]), node('PRJ-9')];

  it('finds the root by its own key', () => {
    expect(rootOf(roots, 'PRJ-9')?.key).toBe('PRJ-9');
  });

  it('finds the root holding a deep child', () => {
    expect(rootOf(roots, 'PRJ-3')?.key).toBe('PRJ-1');
  });

  it('is null where no root holds the key', () => {
    expect(rootOf(roots, 'PRJ-404')).toBeNull();
  });
});

describe('optionsRecommendedFirst', () => {
  it('moves the recommended option up and keeps the rest in order', () => {
    const options = [
      { label: 'a', detail: null, recommended: false },
      { label: 'b', detail: null, recommended: true },
      { label: 'c', detail: null, recommended: false },
    ];
    expect(optionsRecommendedFirst(options).map((o) => o.label)).toEqual(['b', 'a', 'c']);
  });
});

describe('holdsWords', () => {
  it('says issue once and issues otherwise', () => {
    expect(holdsWords(3)).toBe('Holds 3 issues');
    expect(holdsWords(1)).toBe('Holds 1 issue');
    expect(holdsWords(0)).toBe('Holds nothing');
  });
});

describe('thenWords', () => {
  it('names both clauses', () => {
    expect(thenWords(2, 1)).toBe('Then 2 more to answer, and 1 decided without you to look over');
  });

  it('leaves out a clause at zero', () => {
    expect(thenWords(2, 0)).toBe('Then 2 more to answer');
    expect(thenWords(0, 1)).toBe('Then 1 decided without you to look over');
  });

  it('says nothing else is waiting when both are zero', () => {
    expect(thenWords(0, 0)).toBe('Nothing else is waiting');
  });
});

describe('keepOption', () => {
  it('is the recommended label, or null with none or no options', () => {
    expect(
      keepOption([
        { label: 'a', detail: null, recommended: false },
        { label: 'b', detail: null, recommended: true },
      ]),
    ).toBe('b');
    expect(keepOption([{ label: 'a', detail: null, recommended: false }])).toBeNull();
    expect(keepOption(null)).toBeNull();
  });
});

describe('outcomeWords', () => {
  const closedAt = '2026-02-03T10:00:00Z';
  const date = new Date(closedAt).toLocaleDateString();
  const item = (over: Partial<BallotQuestion>): BallotQuestion => ({ ...ask(1), issueStatus: 'Done', closedAt, ...over });

  it('says the column, the day it closed, and that its pull request merged', () => {
    expect(outcomeWords(item({ merged: true }))).toBe(`It stands in Done, closed ${date}, its pull request merged.`);
  });

  it('says its work landed on the trunk where there was no merge but a landing', () => {
    expect(outcomeWords(item({ merged: false, landings: [{ canonical: 'a/b', sha: 'abc' }] }))).toBe(
      `It stands in Done, closed ${date}, its work landed on the trunk.`,
    );
  });

  it('leaves out the clause for neither, and for a null closedAt', () => {
    expect(outcomeWords(item({ merged: false, landings: [] }))).toBe(`It stands in Done, closed ${date}.`);
    expect(outcomeWords(item({ closedAt: null, merged: true }))).toBe('It stands in Done, its pull request merged.');
  });

  it('is empty when the route carries nothing', () => {
    expect(outcomeWords(ask(1))).toBe('');
  });
});

describe('programAnswer', () => {
  const comment = (over: Partial<Comment>): Comment => ({
    id: 1,
    author: 'hatch-loop',
    body: 'Went with the first store.',
    kind: 'answer',
    answersId: 9,
    options: null,
    createdAt: '2026-02-03T10:00:00Z',
    deliveredAt: null,
    deliveredTo: null,
    level: null,
    answeredAfter: false,
    authorKind: 'key',
    ...over,
  });

  it('is null where no answer is a key\'s', () => {
    expect(programAnswer([])).toBeNull();
    expect(programAnswer([comment({ authorKind: 'person' })])).toBeNull();
    expect(programAnswer([comment({ authorKind: null })])).toBeNull();
  });

  it('splits the first key answer at its first line', () => {
    const result = programAnswer([comment({ body: 'Went with the first store.\n\nSee the thread for why.' })]);
    expect(result).toEqual({ by: 'hatch-loop', first: 'Went with the first store.', rest: 'See the thread for why.' });
  });

  it('is the whole body as the first line where there is only one', () => {
    expect(programAnswer([comment({ body: 'Went with the first store.' })])).toEqual({
      by: 'hatch-loop',
      first: 'Went with the first store.',
      rest: '',
    });
  });

  it('skips blank leading lines', () => {
    expect(programAnswer([comment({ body: '\n\n  \nWent with it.\nMore.' })])).toEqual({
      by: 'hatch-loop',
      first: 'Went with it.',
      rest: 'More.',
    });
  });

  it('takes the first key answer where a person also answered', () => {
    const result = programAnswer([comment({ body: 'Key answer.' }), comment({ authorKind: 'person', body: 'Person answer.' })]);
    expect(result?.first).toBe('Key answer.');
  });
});

const now = new Date('2026-01-10T12:00:00Z');
const minutesOn = (minutes: number) => new Date(now.getTime() + minutes * 60_000).toISOString();

const clock = (over: Partial<QuestionSettle> = {}): QuestionSettle => ({
  at: minutesOn(40),
  option: 'per-node',
  needsPerson: false,
  why: null,
  whyText: null,
  stoppedAt: null,
  waitMinutes: null,
  ...over,
});

const open = (over: Partial<Question> = {}): Question => ({
  ...ask(1).question,
  undo: 'easy',
  settle: clock(),
  ...over,
});

describe('relativeWords', () => {
  it.each([
    [0.5, 'any moment now'],
    [-10, 'any moment now'],
    [1, 'in 1 minute'],
    [40, 'in 40 minutes'],
    [59, 'in 59 minutes'],
    [60, 'in 1 hour'],
    [150, 'in 3 hours'],
    [47 * 60, 'in 47 hours'],
    [48 * 60, 'in 2 days'],
    [72 * 60, 'in 3 days'],
  ])('reads %s minutes ahead as "%s"', (minutes, words) => {
    expect(relativeWords(minutesOn(minutes), now)).toBe(words);
  });
});

describe('settleWords', () => {
  it('says when it goes ahead, on what, and how easy it is to undo', () => {
    const at = minutesOn(40);
    expect(settleWords(open({ settle: clock({ at }) }), now)).toBe(
      `Goes ahead on "per-node" at ${timeOfDay(at)}, in 40 minutes. Easy to undo.`,
    );
  });

  it('says hard where the recommendation is hard to undo', () => {
    expect(settleWords(open({ undo: 'hard' }), now)).toMatch(/ Hard to undo\.$/);
  });

  it('leaves the undo clause out where nobody graded it', () => {
    const words = settleWords(open({ undo: null }), now);
    expect(words).toMatch(/in 40 minutes\.$/);
    expect(words).not.toContain('undo');
  });

  it('says where the recommendation needs a person', () => {
    const at = minutesOn(40);
    expect(settleWords(open({ settle: clock({ option: 'skip', needsPerson: true, at }) }), now)).toBe(
      `Goes ahead on "skip" at ${timeOfDay(at)}, in 40 minutes, since the recommendation needs a person. Easy to undo.`,
    );
  });

  it('says any moment now where it is past due', () => {
    expect(settleWords(open({ settle: clock({ at: minutesOn(-5) }) }), now)).toContain(', any moment now.');
  });

  it('reads hours and days', () => {
    expect(settleWords(open({ settle: clock({ at: minutesOn(120) }) }), now)).toContain('in 2 hours.');
    expect(settleWords(open({ settle: clock({ at: minutesOn(60 * 72) }) }), now)).toContain('in 3 days.');
  });

  it('gives the sentence where it never settles', () => {
    const settle = clock({ at: null, option: null, why: 'no-wait', whyText: 'This project has no clock.' });
    expect(settleWords(open({ settle }), now)).toBe('This project has no clock.');
  });

  it('says the clock is stopped, whatever the sentence', () => {
    const settle = clock({ at: null, option: null, why: 'stopped', whyText: 'Stopped.', stoppedAt: minutesOn(-1) });
    expect(settleWords(open({ settle }), now)).toBe('The clock is stopped. It waits for you.');
  });

  it('says nothing where there is no forecast', () => {
    expect(settleWords(open({ settle: null }), now)).toBe('');
    expect(settleWords(open({ settle: undefined }), now)).toBe('');
  });
});

describe('settledWords', () => {
  const settledAt = '2026-01-10T11:00:00Z';
  const settled = (over: Partial<Question> = {}): Question =>
    open({ lookBack: true, level: 'build', settledAt, settledOn: 'per-node', settle: clock({ at: null, waitMinutes: 60 }), ...over });

  it('says what the board went ahead on, when, after which wait, and at which level', () => {
    expect(settledWords(settled())).toBe(
      `The board went ahead on "per-node" at ${timeOfDay(settledAt)}, after the 1-hour wait for easy questions, at build.`,
    );
  });

  it('names a wait that is not whole hours in minutes, and hard questions', () => {
    expect(settledWords(settled({ undo: 'hard', settle: clock({ at: null, waitMinutes: 90 }) }))).toContain(
      'after the 90-minute wait for hard questions, at build.',
    );
  });

  it('leaves the wait out where it was settled before it was recorded', () => {
    expect(settledWords(settled({ settle: clock({ at: null, waitMinutes: null }) }))).toBe(
      `The board went ahead on "per-node" at ${timeOfDay(settledAt)}, at build.`,
    );
  });

  it('leaves the option out where none stands', () => {
    expect(settledWords(settled({ settledOn: null }))).toMatch(/^The board went ahead at /);
  });

  it('says nothing where it never settled', () => {
    expect(settledWords(open())).toBe('');
  });
});
