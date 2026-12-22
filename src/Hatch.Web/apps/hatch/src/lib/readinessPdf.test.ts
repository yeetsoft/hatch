import { describe, expect, it } from 'vitest';
import { READINESS_PDF_ROUTE, allTicked, canDownload, leaveOutOf, readinessPdfHref, tick, untick } from './readinessPdf';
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

describe('the readiness file address', () => {
  it('carries the project, since, offset and reader, and one leaveOut for each id', () => {
    const href = readinessPdfHref({
      projectId: 7,
      since: '2026-12-07T12:00:00Z',
      offsetMinutes: -330,
      written: 'team',
      leaveOut: [11, 20],
    });
    const url = new URL(href, 'http://hatch.test');

    expect(url.pathname).toBe(READINESS_PDF_ROUTE);
    expect(url.searchParams.get('projectId')).toBe('7');
    expect(url.searchParams.get('since')).toBe('2026-12-07T12:00:00Z');
    expect(url.searchParams.get('offsetMinutes')).toBe('-330');
    expect(url.searchParams.get('written')).toBe('team');
    expect(url.searchParams.getAll('leaveOut')).toEqual(['11', '20']);
  });

  it('carries no leaveOut where nothing is unticked, and writes the colons of since safely', () => {
    const href = readinessPdfHref({ projectId: 7, since: '2026-12-07T12:00:00+02:00', offsetMinutes: 0, written: 'client', leaveOut: [] });

    expect(href).not.toContain('leaveOut');
    expect(href).toContain('since=2026-12-07T12%3A00%3A00%2B02%3A00');
  });
});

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
