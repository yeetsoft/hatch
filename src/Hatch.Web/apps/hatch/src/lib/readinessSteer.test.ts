import { describe, expect, it } from 'vitest';
import { draftSummary } from './productPage';
import {
  appendPage,
  changeWords,
  climbWords,
  costWords,
  draftWords,
  goalWords,
  hasMore,
  levelWords,
  moreWords,
  movedWords,
  numberWords,
  productPath,
  readinessMode,
  shapingWords,
  startWords,
  withReadinessMode,
} from './readinessSteer';
import type { ReadinessAreaRow, ReadinessClimb } from '../types';

const address = (search: string) => new URLSearchParams(search);
const now = new Date('2027-01-10T12:00:00Z');

const climb = (over: Partial<ReadinessClimb>): ReadinessClimb => ({
  state: 'at_rest',
  open: false,
  level: null,
  issueKey: null,
  workKeys: null,
  place: null,
  reason: null,
  leftOpen: null,
  ...over,
});

const row = (over: Partial<ReadinessAreaRow> = {}): ReadinessAreaRow => ({
  kind: 'area',
  id: 1,
  projectKey: 'AER',
  name: 'Alerts',
  ...over,
});

describe('the side the address names', () => {
  it('is Steer where the address names neither side nor anything only the chart draws', () => {
    expect(readinessMode(address(''))).toBe('steer');
    expect(readinessMode(address('scope=AER'))).toBe('steer');
  });

  it('is the report for view=report', () => {
    expect(readinessMode(address('view=report'))).toBe('report');
  });

  it('is the report for an old link to an area, a pace or a since date', () => {
    for (const search of ['area=4', 'scope=AER&pace=AER', 'since=2027-01-01T00:00:00Z']) {
      expect(readinessMode(address(search)), search).toBe('report');
    }
  });

  it('is what view says where view is there', () => {
    expect(readinessMode(address('view=steer&area=4'))).toBe('steer');
    expect(readinessMode(address('view=other'))).toBe('steer');
  });

  it('is written as view=report, and Steer drops what would open the chart again', () => {
    expect(withReadinessMode(address('scope=AER'), 'report').toString()).toBe('scope=AER&view=report');
    expect(withReadinessMode(address('scope=AER&view=report&area=4&pace=AER&since=x'), 'steer').toString()).toBe(
      'scope=AER',
    );
  });

  it('leaves the address it was given alone', () => {
    const params = address('area=4');
    withReadinessMode(params, 'steer');
    expect(params.toString()).toBe('area=4');
  });

  it('sends a press on a row to the area on the chart', () => {
    expect(productPath(12)).toBe('/portfolio?view=report&area=12');
    expect(readinessMode(address(productPath(12).split('?')[1]))).toBe('report');
  });
});

describe('the words of a row', () => {
  it('says TRL where the project has no ladder, so the row has no climb, and Level where it has', () => {
    expect(levelWords(row({ level: 6, levelName: 'Shipped', climb: climb({}) }))).toBe('Level 6 Shipped');
    expect(levelWords(row({ level: 6, levelName: 'Shown in a relevant setting' }))).toBe('TRL 6 Shown in a relevant setting');
    expect(levelWords(row({ level: 0, levelName: 'Not yet at level 1' }))).toBe('TRL 0 Not yet at level 1');
    expect(levelWords(row())).toBeNull();
  });

  it('says the goal, its day, and whether it is met or past', () => {
    const goal = { level: 8, levelName: 'Complete', met: false, pastDate: false };

    expect(goalWords(row({ climb: climb({}), goal: { ...goal, by: '2027-02-15' } }))).toBe('Goal: Level 8 by 15 Feb 2027');
    expect(goalWords(row({ goal }))).toBe('Goal: TRL 8');
    expect(goalWords(row({ goal: { ...goal, met: true } }))).toBe('Goal: TRL 8, met');
    expect(goalWords(row({ goal: { ...goal, by: '2026-02-15', pastDate: true } }))).toBe(
      'Goal: TRL 8 by 15 Feb 2026, past its day',
    );
    expect(goalWords(row())).toBe('No goal set');
  });

  it('draws a climb as a pill and the work behind it', () => {
    const of = (over: Partial<ReadinessClimb>) => climbWords(row({ climb: climb(over) }));

    expect(of({ state: 'climbing', level: 7, issueKey: 'AER-241' })).toEqual({
      tone: 'climbing',
      pill: 'Climbing to 7',
      lead: null,
      keys: ['AER-241'],
    });
    expect(of({ state: 'climbing', level: 6, workKeys: ['AER-250'] })).toMatchObject({ lead: 'on the board:', keys: ['AER-250'] });
    expect(of({ state: 'climbing', level: 6 })).toMatchObject({ lead: 'not filed yet', keys: [] });
    expect(of({ state: 'climbing' })).toBeNull();
    expect(of({ state: 'waiting', place: 2 })).toMatchObject({ tone: 'waiting', pill: 'Waiting, 2nd in line', lead: null });
    expect(of({ state: 'waiting', reason: 'No playbook covers it.' })).toMatchObject({
      pill: 'Waiting',
      lead: 'No playbook covers it.',
    });
    expect(of({ state: 'at_rest', leftOpen: ['AER-198', 'AER-203'] })).toEqual({
      tone: 'rest',
      pill: 'At rest',
      lead: 'still open:',
      keys: ['AER-198', 'AER-203'],
    });
    expect(of({ state: 'at_rest' })).toMatchObject({ pill: 'At rest', lead: null, keys: [] });
    expect(climbWords(row())).toBeNull();
  });

  it('does not say a climb’s reason twice where the row already waits on a person for it', () => {
    const waits = row({
      climb: climb({ state: 'waiting', reason: 'No playbook covers it.' }),
      waitsOn: { who: 'person', why: 'No playbook covers it.' },
    });

    expect(climbWords(waits)?.lead).toBeNull();
  });

  it('says where an ask for the next levels stands', () => {
    const shaping = { state: 'waiting' as const, place: 3, issueKey: null, askedBy: 'a', askedAt: now.toISOString() };

    expect(shapingWords(row({ shaping }))).toEqual({ lead: 'Shaping: 3rd in line', key: null });
    expect(shapingWords(row({ shaping: { ...shaping, state: 'under_way', place: null, issueKey: 'AER-9' } }))).toEqual({
      lead: 'Shaping:',
      key: 'AER-9',
    });
    expect(shapingWords(row())).toBeNull();
  });

  it('says how many drafts an area holds and at which levels, lowest first', () => {
    const drafts = [
      { level: 6, count: 1 },
      { level: 5, count: 2 },
    ];

    expect(draftWords(row({ drafts, climb: climb({}) }))).toBe('2 drafts at Level 5, 1 at Level 6');
    expect(draftWords(row({ drafts: [{ level: 4, count: 1 }] }))).toBe('1 draft at TRL 4');
    expect(draftWords(row())).toBeNull();
    expect(draftWords(row({ drafts: [] }))).toBeNull();
    expect(draftSummary([{ level: 5, count: 0 }])).toBeNull();
    expect(draftSummary([{ level: 7, count: 3 }])).toBe('3 drafts at Level 7');
    expect(hasMore(row({ drafts }))).toBe(true);
  });

  it('says a change in percent, leaving out one with no earlier value or an earlier 0', () => {
    expect(changeWords(1204, 1075, 7)).toEqual({ text: '+12% 7d', tone: 'up' });
    expect(changeWords(96, 100, 28)).toEqual({ text: '-4% 28d', tone: 'down' });
    expect(changeWords(100, 100, 7)).toEqual({ text: '0% 7d', tone: 'flat' });
    expect(changeWords(999, 1000, 7)).toEqual({ text: '0% 7d', tone: 'flat' });
    expect(changeWords(-5, -10, 7)).toEqual({ text: '+50% 7d', tone: 'up' });
    expect(changeWords(5, null, 7)).toBeNull();
    expect(changeWords(5, undefined, 7)).toBeNull();
    expect(changeWords(5, 0, 7)).toBeNull();
  });

  it('says a number’s name, value and the changes it has', () => {
    expect(numberWords({ name: 'visits', day: '2027-01-09', value: 1204, sevenDaysBefore: 1075 })).toEqual({
      text: 'visits 1,204',
      changes: [{ text: '+12% 7d', tone: 'up' }],
    });
  });

  it('says the cost, the move and the start a key made', () => {
    expect(costWords({ spentUsd: 186.4, unpricedSessions: 3 })).toBe('$186.40 (3 unpriced)');
    expect(costWords({ spentUsd: 42.1, unpricedSessions: 0 })).toBe('$42.10');
    expect(movedWords('2027-01-08T12:00:00Z', now)).toBe('moved 2 days ago');
    expect(
      startWords({ pitchId: 1, title: 'Retry failed charges', key: 'k', call: 'yes', at: '2027-01-08T12:00:00Z' }, now),
    ).toBe('k started \u201cRetry failed charges\u201d 2 days ago');
    expect(
      startWords(
        { pitchId: 1, title: 'Retry failed charges', key: 'ci', call: 'yes', at: '2027-01-08T12:00:00Z', reason: 'Small and safe.' },
        now,
      ),
    ).toBe('ci started \u201cRetry failed charges\u201d 2 days ago: Small and safe.');
  });

  it('has nothing behind More where the card already says it all', () => {
    const number = { name: 'visits', day: '2027-01-09', value: 1 };

    expect(hasMore(row({ numbers: [number] }))).toBe(false);
    expect(hasMore(row({ numbers: [number, { ...number, name: 'sales' }] }))).toBe(true);
    expect(hasMore(row({ waitsOn: { who: 'person', why: 'x' } }))).toBe(true);
    expect(
      hasMore(row({ startedByAgent: { pitchId: 1, title: 't', key: 'k', call: 'yes', at: now.toISOString() } })),
    ).toBe(true);
  });
});

describe('the pages of the list', () => {
  const page = (rows: ReadinessAreaRow[], total: number) => ({ readAt: now.toISOString(), total, rows, proposals: [] });
  const areas = (from: number, to: number, projectKey = 'AER') =>
    Array.from({ length: to - from + 1 }, (_, i) => row({ id: from + i, projectKey }));

  it('adds each page to the end and is done once every row is received', () => {
    const first = appendPage(null, page(areas(1, 2), 3), []);
    expect(first).toMatchObject({ received: 2, total: 3, done: false });

    const second = appendPage(first, page(areas(3, 3), 3), []);
    expect(second.rows.map((r) => r.id)).toEqual([1, 2, 3]);
    expect(second.done).toBe(true);
  });

  it('keeps the rows of the projects in scope, counting every row received', () => {
    const list = appendPage(null, page([...areas(1, 1), ...areas(2, 2, 'BIL')], 2), ['bil']);

    expect(list.rows.map((r) => r.id)).toEqual([2]);
    expect(list).toMatchObject({ received: 2, done: true });
  });

  it('keeps a row read twice once', () => {
    const first = appendPage(null, page(areas(1, 2), 4), []);
    const second = appendPage(first, page(areas(2, 3), 4), []);

    expect(second.rows.map((r) => r.id)).toEqual([1, 2, 3]);
    expect(second.received).toBe(4);
  });

  it('is done at an empty page, whatever the total says', () => {
    expect(appendPage(appendPage(null, page(areas(1, 2), 9), []), page([], 9), []).done).toBe(true);
  });

  it('carries each project across the pages by id, the later read standing', () => {
    const withProjects = (rows: ReadinessAreaRow[], projects: { id: number; key: string; areasClimbing?: number }[]) => ({
      ...page(rows, 4),
      projects,
    });
    const first = appendPage(null, withProjects(areas(1, 2), [{ id: 1, key: 'AER', areasClimbing: 1 }]), []);
    const second = appendPage(
      first,
      withProjects(areas(3, 4), [
        { id: 1, key: 'AER', areasClimbing: 2 },
        { id: 2, key: 'BIL' },
      ]),
      [],
    );

    expect(second.projects).toEqual([
      { id: 1, key: 'AER', areasClimbing: 2 },
      { id: 2, key: 'BIL' },
    ]);
  });

  it('holds no projects where a page names none', () => {
    expect(appendPage(null, page(areas(1, 1), 1), []).projects).toEqual([]);
  });

  it('counts the pages read', () => {
    const first = appendPage(null, page(areas(1, 2), 4), []);

    expect(first.pages).toBe(1);
    expect(appendPage(first, page(areas(3, 4), 4), []).pages).toBe(2);
  });

  it('keeps the latest page\u2019s proposals, of the projects in scope', () => {
    const pitch = (id: number, projectKey: string) => row({ kind: 'proposal', id, projectKey });
    const first = appendPage(null, { ...page(areas(1, 1), 2), proposals: [pitch(1, 'AER'), pitch(2, 'BIL')] }, []);
    expect(first.proposals.map((p) => p.id)).toEqual([1, 2]);

    const second = appendPage(first, { ...page(areas(2, 2), 2), proposals: [pitch(3, 'AER'), pitch(4, 'BIL')] }, ['bil']);
    expect(second.proposals.map((p) => p.id)).toEqual([4]);
  });

  it('says the count on the press, and none where rows are left out here', () => {
    expect(moreWords({ received: 200, total: 1000 }, false)).toBe('200 of 1,000 areas · Show more');
    expect(moreWords({ received: 200, total: 1000 }, true)).toBe('Show more areas');
  });
});
