import { describe, expect, it } from 'vitest';
import { comparePickerRows, pickerRows } from './pickerOrder';
import type { IssueCard } from '../types';

/* Spread onto rather than written whole, so a new field on IssueCard is one
   edit here and not one per case - the same shape filter.test.ts uses. */
const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'HATCH-1',
  projectKey: 'HATCH',
  type: 'epic',
  title: 'Hatch Parent Issue Picker Update',
  statusId: 1,
  rank: 1024,
  parentKey: null,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  expedited: false,
  priority: 'normal',
  priorityOwn: 'normal',
  priorityFrom: null,
  preApproval: 'none',
  preApprovalOwn: 'none',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'agent',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  express: false,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  createdBy: 'Britta Perry',
  projectPriority: 'normal',
  ...over,
});

/** An issue last active on a day of January, or never where none is given. */
const row = (key: string, day?: number) => ({
  key,
  activityAt: day === undefined ? null : `2026-01-${String(day).padStart(2, '0')}T00:00:00Z`,
});

/** The keys, in the order a picker would draw them for what is typed. */
const ordered = (typed: string, home: string | undefined, ...rows: ReturnType<typeof row>[]): string[] =>
  [...rows].sort(comparePickerRows(typed, home)).map((r) => r.key);

describe('comparePickerRows', () => {
  it('lists the issue whose whole key was typed first, above newer and home ones', () => {
    for (const typed of ['HA-4', 'ha-4', 'ha4', '  HA-4  ']) {
      expect(ordered(typed, 'AER', row('AER-1', 9), row('HA-41', 8), row('HA-4', 1))[0]).toBe('HA-4');
    }
  });

  it('does not read a bare number or several words as a whole key', () => {
    expect(ordered('4', undefined, row('HA-4', 1), row('HA-40', 9))).toEqual(['HA-40', 'HA-4']);
    expect(ordered('ha 4', undefined, row('HA-4', 1), row('HA-40', 9))).toEqual(['HA-40', 'HA-4']);
  });

  it('lists the home project first, then every other project as one group', () => {
    const rows = [row('AER-1', 1), row('ZED-1', 5), row('HA-1', 2), row('AER-2', 9)];

    expect(ordered('', 'ha', ...rows)).toEqual(['HA-1', 'AER-2', 'ZED-1', 'AER-1']);
    expect(ordered('', undefined, ...rows)).toEqual(['AER-2', 'ZED-1', 'HA-1', 'AER-1']);
  });

  it('lists a key match before a newer row matched by its title', () => {
    expect(ordered('12', undefined, row('HA-7', 9), row('HA-120', 1))).toEqual(['HA-120', 'HA-7']);
    expect(ordered('aer', undefined, row('HA-7', 9), row('AER-3', 1))).toEqual(['AER-3', 'HA-7']);
  });

  it('keeps the home project above another project’s key match', () => {
    expect(ordered('12', 'HA', row('AER-12', 9), row('HA-7', 1))).toEqual(['HA-7', 'AER-12']);
  });

  it('lists the most recently active first, and a row with no time last', () => {
    const rows = [row('HA-1'), row('HA-2', 3), row('HA-3', 7), { key: 'HA-4' }];

    expect([...rows].sort(comparePickerRows('', undefined)).map((r) => r.key)).toEqual([
      'HA-3',
      'HA-2',
      'HA-1',
      'HA-4',
    ]);
  });

  it('compares times as instants rather than as text', () => {
    const earlier = { key: 'HA-1', activityAt: '2026-01-01T10:00:00+02:00' };
    const later = { key: 'HA-2', activityAt: '2026-01-01T09:00:00Z' };

    expect([earlier, later].sort(comparePickerRows('', undefined))).toEqual([later, earlier]);
  });

  it('breaks a tie by key, the home project first', () => {
    expect(ordered('', undefined, row('HA-10', 1), row('HA-9', 1), row('AER-2', 1))).toEqual([
      'AER-2',
      'HA-9',
      'HA-10',
    ]);
    expect(ordered('', 'HA', row('AER-2'), row('HA-9'))).toEqual(['HA-9', 'AER-2']);
  });

  it('puts a recently active key of another project above an old one', () => {
    expect(ordered('123', undefined, row('ITEM-123', 1), row('OPS-123', 20))).toEqual(['OPS-123', 'ITEM-123']);
  });
});

describe('pickerRows', () => {
  const cards = [
    card({ key: 'HATCH-10', title: 'The board is read', activityAt: '2026-01-04T00:00:00Z' }),
    card({ key: 'HATCH-2', title: 'Parent picker, the rule', activityAt: '2026-01-02T00:00:00Z' }),
    card({ key: 'HATCH-1000', title: 'Parent picker, the control', activityAt: '2026-01-03T00:00:00Z' }),
    card({ key: 'HATCH-9', title: 'Something else entirely' }),
  ];

  it('returns everything, most recently active first, when nothing was typed', () => {
    expect(pickerRows(cards, '').map((c) => c.key)).toEqual(['HATCH-10', 'HATCH-1000', 'HATCH-2', 'HATCH-9']);
  });

  it('lists the home project first when one is given', () => {
    const mixed = [card({ key: 'AER-1' }), card({ key: 'HATCH-3' }), card({ key: 'HATCH-1' })];
    expect(pickerRows(mixed, '', 'HATCH').map((c) => c.key)).toEqual(['HATCH-1', 'HATCH-3', 'AER-1']);
    expect(pickerRows(mixed, '').map((c) => c.key)).toEqual(['AER-1', 'HATCH-1', 'HATCH-3']);
  });

  it('filters and orders in one pass', () => {
    expect(pickerRows(cards, 'picker').map((c) => c.key)).toEqual(['HATCH-1000', 'HATCH-2']);
  });

  it('answers with nothing when nothing matches', () => {
    expect(pickerRows(cards, 'nothing here')).toEqual([]);
  });

  it('leaves the array it was handed exactly as it was', () => {
    const before = cards.map((c) => c.key);
    pickerRows(cards, '');
    expect(cards.map((c) => c.key)).toEqual(before);
  });
});
