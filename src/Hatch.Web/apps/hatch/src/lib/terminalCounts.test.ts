import { describe, expect, it } from 'vitest';
import { fullCount } from './terminalCounts';
import type { TerminalCount } from '../types';

const counts: TerminalCount[] = [
  { statusId: 9, projectKey: 'AA', count: 200 },
  { statusId: 9, projectKey: 'BB', count: 50 },
  { statusId: 12, projectKey: 'AA', count: 4 },
];

describe('fullCount', () => {
  it('is null where the read was not limited', () => {
    expect(fullCount(undefined, 9, [])).toBeNull();
    expect(fullCount(undefined, 9, ['AA'])).toBeNull();
  });

  it('sums every project when none is scoped', () => {
    expect(fullCount(counts, 9, [])).toBe(250);
  });

  it('reads one project', () => {
    expect(fullCount(counts, 9, ['BB'])).toBe(50);
  });

  it('sums the projects in scope and leaves the others out', () => {
    expect(fullCount(counts, 9, ['AA', 'BB'])).toBe(250);
    expect(fullCount(counts, 9, ['AA', 'CC'])).toBe(200);
  });

  it('keeps each status apart', () => {
    expect(fullCount(counts, 12, [])).toBe(4);
  });

  it('is 0 for a status with no entry, and for a project with none', () => {
    expect(fullCount(counts, 77, [])).toBe(0);
    expect(fullCount(counts, 12, ['BB'])).toBe(0);
    expect(fullCount([], 9, [])).toBe(0);
  });
});
