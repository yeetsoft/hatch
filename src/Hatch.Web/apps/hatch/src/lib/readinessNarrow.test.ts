import { describe, expect, it } from 'vitest';
import { narrowRead } from './readinessNarrow';
import type { ReadinessArea, ReadinessRead } from '../types';

const area = (id: number, parentId: number | null): ReadinessArea =>
  ({ id, parentId, name: `Area ${id}`, capabilities: [] }) as unknown as ReadinessArea;

const READ = {
  readAt: '2026-12-22T10:42:00Z',
  since: '2026-12-07T00:00:00Z',
  basis: 'chosen',
  levels: [],
  stages: [],
  projects: [{ id: 1, key: 'ALP', name: 'Alpha', areas: [area(1, null), area(2, 1), area(3, 1), area(4, null), area(5, 4)] }],
} as unknown as ReadinessRead;

const ids = (read: ReadinessRead) => read.projects[0].areas.map((a) => a.id);

describe('narrowing a read', () => {
  it('leaves a child out alone', () => {
    expect(ids(narrowRead(READ, [2]))).toEqual([1, 3, 4, 5]);
  });

  it('leaves a parent out with every area under it', () => {
    expect(ids(narrowRead(READ, [1]))).toEqual([4, 5]);
  });

  it('leaves out each id listed', () => {
    expect(ids(narrowRead(READ, [1, 5]))).toEqual([4]);
  });

  it('leaves nothing out with none listed', () => {
    expect(ids(narrowRead(READ, []))).toEqual([1, 2, 3, 4, 5]);
  });

  it('leaves nothing out for ids that match nothing', () => {
    expect(ids(narrowRead(READ, [99, 0]))).toEqual([1, 2, 3, 4, 5]);
  });

  it('keeps the rest of the read', () => {
    const narrowed = narrowRead(READ, [1]);

    expect(narrowed.readAt).toBe(READ.readAt);
    expect(narrowed.projects[0].name).toBe('Alpha');
  });

  it('does not change the read it is given', () => {
    narrowRead(READ, [1, 4]);

    expect(ids(READ)).toEqual([1, 2, 3, 4, 5]);
  });
});
