import { describe, expect, it } from 'vitest';
import { allTicked, canDownload, leaveOutOf, tick, untick } from './readinessAreaTicks';
import type { ReadinessArea, ReadinessProject } from '../types';

const area = (id: number, parentId: number | null = null): ReadinessArea => ({
  id,
  projectId: 1,
  parentId,
  name: `Area ${id}`,
  summary: null,
  level: 3,
  levelName: 'Concept',
  levelStage: 'Concept',
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
});

/* 10 with 11 and 12 under it, then 20 alone, then 30 with 31 under it. */
const project: ReadinessProject = {
  id: 7,
  key: 'AER',
  name: 'Aerial',
  areas: [area(10), area(11, 10), area(12, 10), area(20), area(30), area(31, 30)],
};

const ids = (set: ReadonlySet<number>) => [...set].sort((a, b) => a - b);

describe('ticking areas', () => {
  it('starts with every area ticked, and leaves nothing out', () => {
    const all = allTicked(project);

    expect(ids(all)).toEqual([10, 11, 12, 20, 30, 31]);
    expect(leaveOutOf(project, all)).toEqual([]);
  });

  it('unticking an area unticks those under it', () => {
    expect(ids(untick(project, allTicked(project), 10))).toEqual([20, 30, 31]);
  });

  it('unticks an area under another alone', () => {
    expect(ids(untick(project, allTicked(project), 11))).toEqual([10, 12, 20, 30, 31]);
  });

  it('ticking an area under an unticked one ticks that one too, and not its other children', () => {
    const none = untick(project, allTicked(project), 10);

    expect(ids(tick(project, none, 12))).toEqual([10, 12, 20, 30, 31]);
  });

  it('ticks a top-level area alone', () => {
    const none = untick(project, allTicked(project), 10);

    expect(ids(tick(project, none, 10))).toEqual([10, 20, 30, 31]);
  });

  it('does not change the set it is given', () => {
    const all = allTicked(project);
    untick(project, all, 10);
    tick(project, new Set<number>(), 11);

    expect(all.size).toBe(6);
  });

  it('names what is unticked in the page order, whatever order it was unticked in', () => {
    let ticked: ReadonlySet<number> = allTicked(project);
    ticked = untick(project, ticked, 31);
    ticked = untick(project, ticked, 20);
    ticked = untick(project, ticked, 11);

    expect(leaveOutOf(project, ticked)).toEqual([11, 20, 31]);
  });

  it('offers no download while nothing is ticked', () => {
    expect(canDownload(allTicked(project))).toBe(true);
    expect(canDownload(new Set())).toBe(false);
    expect(canDownload(new Set([20]))).toBe(true);
  });
});
