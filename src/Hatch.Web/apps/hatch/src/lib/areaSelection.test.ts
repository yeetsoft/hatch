import { describe, expect, it } from 'vitest';
import {
  EVERY_MATCH_PAGE,
  SELECT_CAP,
  VERDICT_CAP,
  capFor,
  clear,
  countWords,
  isSelectable,
  rowKey,
  selectEveryMatch,
  selectLoaded,
  selectionKind,
  toggleOne,
  toggleRun,
} from './areaSelection';
import type { ReadinessAreaList, ReadinessAreaRow } from '../types';

const row = (over: Partial<ReadinessAreaRow> = {}): ReadinessAreaRow => ({
  kind: 'area',
  id: 1,
  projectKey: 'AER',
  name: 'Alerts',
  ...over,
});

describe('ticking rows', () => {
  it('keys a row by its kind, since the two id spaces can collide', () => {
    expect(rowKey(row({ id: 41 }))).toBe('area:41');
    expect(rowKey(row({ kind: 'proposal', id: 9 }))).toBe('proposal:9');
    expect(rowKey(row({ id: 9 }))).not.toBe(rowKey(row({ kind: 'proposal', id: 9 })));
  });

  it('puts no tick on a heading', () => {
    expect(isSelectable(row({ heading: true }))).toBe(false);
    expect(isSelectable(row())).toBe(true);
  });

  it('toggles one key into a new set and back, leaving the old set alone', () => {
    const none = new Set<string>();
    const one = toggleOne(none, 'area:1');

    expect([...one]).toEqual(['area:1']);
    expect(none.size).toBe(0);
    expect(toggleOne(one, 'area:1').size).toBe(0);
  });

  const keys = ['area:1', 'area:2', 'area:3', 'area:4', 'area:5'];

  it('ticks the run between two rows, whichever is first, keeping what was ticked', () => {
    expect([...toggleRun(new Set(['area:5']), keys, 'area:2', 'area:4')].sort()).toEqual(['area:2', 'area:3', 'area:4', 'area:5']);
    expect([...toggleRun(new Set(), keys, 'area:4', 'area:2')].sort()).toEqual(['area:2', 'area:3', 'area:4']);
  });

  it('ticks only the clicked row where the run starts at a row not drawn', () => {
    expect([...toggleRun(new Set(), keys, 'area:99', 'area:3')]).toEqual(['area:3']);
  });

  it('ticks every loaded key and clears to a new empty set', () => {
    const all = selectLoaded(new Set(['proposal:7']), keys);
    expect(all.size).toBe(6);
    expect(clear().size).toBe(0);
  });
});

describe('what the ticked rows are', () => {
  const rows = new Map([
    ['area:1', row()],
    ['area:2', row({ id: 2 })],
    ['proposal:9', row({ kind: 'proposal', id: 9 })],
  ]);

  it('reads an area, a proposal, a mix and nothing', () => {
    expect(selectionKind(new Set(['area:1', 'area:2']), rows)).toBe('area');
    expect(selectionKind(new Set(['proposal:9']), rows)).toBe('proposal');
    expect(selectionKind(new Set(['area:1', 'proposal:9']), rows)).toBe('mixed');
    expect(selectionKind(new Set(), rows)).toBe('none');
  });

  it('says the count', () => {
    expect(countWords(1)).toBe('1 selected');
    expect(countWords(40)).toBe('40 selected');
    expect(countWords(1000)).toBe('1,000 selected');
  });

  it('takes the smallest cap the action allows', () => {
    expect(SELECT_CAP).toBe(500);
    expect(VERDICT_CAP).toBe(100);
    expect(capFor('area')).toBe(500);
    expect(capFor('proposal')).toBe(100);
  });
});

describe('every row the list matches', () => {
  const rows = (from: number, to: number, over: Partial<ReadinessAreaRow> = {}) =>
    Array.from({ length: to - from + 1 }, (_, i) => row({ id: from + i, ...over }));

  /** A server of `total` areas, a page at a time; every `heading`th row a heading. */
  const server = (total: number, heading = 0) => {
    const asked: [number, number][] = [];
    const fetchPage = async (offset: number, limit: number): Promise<ReadinessAreaList> => {
      asked.push([offset, limit]);
      const page = rows(offset + 1, Math.min(total, offset + limit)).map((r) => (heading > 0 && r.id % heading === 0 ? { ...r, heading: true } : r));
      return { readAt: '2027-01-10T12:00:00Z', total, rows: page, proposals: [], projects: [{ id: 1, key: 'AER' }] };
    };
    return { fetchPage, asked };
  };

  it('pages at 200 until the total is collected', async () => {
    const { fetchPage, asked } = server(450);
    const every = await selectEveryMatch({ projectId: 1, keys: [] }, SELECT_CAP, fetchPage);

    expect(asked).toEqual([
      [0, EVERY_MATCH_PAGE],
      [200, EVERY_MATCH_PAGE],
      [400, EVERY_MATCH_PAGE],
    ]);
    expect(every.rows).toHaveLength(450);
    expect(every).toMatchObject({ total: 450, capped: false, projects: [{ id: 1, key: 'AER' }] });
  });

  it('leaves headings out of what it ticks', async () => {
    const { fetchPage } = server(10, 5);
    expect((await selectEveryMatch({ projectId: undefined, keys: [] }, SELECT_CAP, fetchPage)).rows).toHaveLength(8);
  });

  it('stops once more than the cap is collected, and says so', async () => {
    const { fetchPage, asked } = server(1000);
    const every = await selectEveryMatch({ projectId: undefined, keys: [] }, SELECT_CAP, fetchPage);

    expect(every.capped).toBe(true);
    expect(asked).toHaveLength(3);
    expect(every.rows.length).toBeGreaterThan(SELECT_CAP);
    expect(every.total).toBe(1000);
  });

  it('is not capped by a list of exactly the cap', async () => {
    const { fetchPage } = server(SELECT_CAP);
    expect((await selectEveryMatch({ projectId: undefined, keys: [] }, SELECT_CAP, fetchPage)).capped).toBe(false);
  });

  it('keeps only the projects in scope', async () => {
    const fetchPage = async (): Promise<ReadinessAreaList> => ({
      readAt: 'x',
      total: 2,
      rows: [row({ id: 1 }), row({ id: 2, projectKey: 'BIL' })],
      proposals: [],
    });

    expect((await selectEveryMatch({ projectId: undefined, keys: ['bil'] }, SELECT_CAP, fetchPage)).rows.map((r) => r.id)).toEqual([2]);
  });
});
