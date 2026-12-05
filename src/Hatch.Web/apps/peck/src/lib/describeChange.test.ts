import { describe, expect, it } from 'vitest';
import type { Aside, QueuedChange } from '../keep/changes';
import { describeAside, describeChange } from './describeChange';
import { formatTime } from './formatTime';

const ZONE = 'Pacific/Auckland';
// 2026-12-05 01:02 UTC is 14:02 in Auckland (UTC+13 in December).
const AT = Date.UTC(2026, 11, 5, 1, 2);
const titles = new Map([
  ['AAA-1', 'Buy milk'],
  ['made-1', 'Call Theo'],
]);

const base = { seq: 1, id: 'c1', madeAt: AT, list: 'AAA' };

describe('formatTime', () => {
  it('is 24-hour HH:mm in the zone it is given', () => {
    expect(formatTime(AT, ZONE)).toBe('14:02');
    expect(formatTime(AT, 'UTC')).toBe('01:02');
  });

  it('pads the hour and never says AM or PM', () => {
    expect(formatTime(Date.UTC(2026, 11, 5, 9, 5), 'UTC')).toBe('09:05');
    expect(formatTime(Date.UTC(2026, 11, 5, 21, 5), 'UTC')).toBe('21:05');
  });

  it('reads midnight as 00, not 24', () => {
    expect(formatTime(Date.UTC(2026, 11, 5, 0, 7), 'UTC')).toBe('00:07');
  });
});

describe('describeChange', () => {
  it.each([
    [{ kind: 'state', todo: 'AAA-1', state: 'done' }, 'Done 14:02 · Buy milk'],
    [{ kind: 'state', todo: 'AAA-1', state: 'dropped' }, 'Dropped 14:02 · Buy milk'],
    [{ kind: 'state', todo: 'AAA-1', state: 'open' }, 'Reopened 14:02 · Buy milk'],
    [{ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Buy oat milk' } } }, 'Renamed 14:02 · Buy milk'],
    [{ kind: 'edit', todo: 'AAA-1', fields: { dueAt: { to: '2026-12-06' } } }, 'Edited 14:02 · Buy milk'],
    [{ kind: 'place', todo: 'AAA-1', above: [], below: [] }, 'Moved 14:02 · Buy milk'],
    [{ kind: 'comment', todo: 'AAA-1', body: 'hi' }, 'Commented on 14:02 · Buy milk'],
    [{ kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task' }, 'Filed 14:02 · Buy milk'],
    [{ kind: 'make', list: 'AAA', fields: { title: 'Call Theo' } }, 'Added 14:02 · Call Theo'],
    [{ kind: 'today', list: 'AAA', after: 'AAA-1' }, 'Moved the line 14:02'],
  ] as [unknown, string][])('says %j as "%s"', (wire, line) => {
    expect(describeChange({ ...base, ...(wire as object) } as QueuedChange, titles, ZONE)).toBe(line);
  });

  it('names a todo made here by its id', () => {
    expect(describeChange({ ...base, kind: 'comment', todo: 'made-1', body: 'x' }, titles, ZONE)).toBe('Commented on 14:02 · Call Theo');
  });

  it('leaves the title off for a todo it does not know', () => {
    expect(describeChange({ ...base, kind: 'state', todo: 'ZZZ-9', state: 'done' }, titles, ZONE)).toBe('Done 14:02');
  });
});

describe('describeAside', () => {
  const change: QueuedChange = { ...base, kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine' } } };

  it('gives the reason of a refused change', () => {
    const aside: Aside = { id: 'c1', seq: 1, change, why: { kind: 'refused', reason: 'Not yours to change' }, at: AT };

    expect(describeAside(aside, titles, ZONE)).toBe('Renamed 14:02 · Buy milk · Not yours to change');
  });

  it('names the fields a clash held back', () => {
    const aside: Aside = {
      id: 'c1',
      seq: 1,
      change,
      why: {
        kind: 'clash',
        held: [
          { field: 'title', sent: 'Mine', now: 'Theirs', by: 'Theo', at: null },
          { field: 'dueAt', sent: 'a', now: 'b', by: null, at: null },
        ],
      },
      at: AT,
    };

    expect(describeAside(aside, titles, ZONE)).toBe('Renamed 14:02 · Buy milk · Changed on Hatch meanwhile: title, dueAt');
  });
});
