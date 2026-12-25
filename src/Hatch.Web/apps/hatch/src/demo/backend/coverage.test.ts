/* Every read in `api/client.ts` is answered, or is on a list that says why not.
   The reads are found by reading the client's source (`clientReads.ts`), so a
   read added to the client and missed here fails this test, which is what
   keeps the demo from rotting. */

import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { sample } from '../sample';
import { readPaths } from './clientReads';
import { installDemoBackend } from './install';

/** Reads of one thing by id where the sample holds nothing to look up. They stay refused. */
const REFUSED = [
  '/api/goose/runs/x',
  '/api/parts/passes/x',
  '/api/me/chat/workspaces/x/suggestion',
  '/api/me/chat/workspaces/x/members',
  '/api/chat/rooms/x/report-schedule/next',
  '/api/chat/rooms/x/flow-schedule/next',
  '/api/chat/rooms/x/readiness-schedule/next',
  '/api/pitches/x',
  '/api/conversations/x',
  '/api/conversations/x/events',
];

/** A path with `x` for each id, given something real to ask about where the backend checks. */
function withRealIds(path: string): string {
  // The activity report is of one actor, and is refused without one.
  if (path === '/api/reports/activity') return `${path}?actor=${encodeURIComponent(sample.people[0].name)}`;
  return path
    .replace('/api/readiness/areas/x', '/api/readiness/areas/1')
    .replace('/api/issues/x', `/api/issues/${sample.issues[0].key}`)
    .replace('/api/plan/x', `/api/plan/${sample.issues[0].key}`)
    .replace('/api/projects/x', `/api/projects/${sample.project.id}`)
    .replace('/api/runners/x', `/api/runners/${sample.runners[0].name}`);
}

const reads = readPaths();
const refused = (path: string): boolean => REFUSED.includes(path);

let restore: () => void = () => {};

beforeEach(() => {
  restore = installDemoBackend({
    now: new Date('2031-03-14T09:30:00Z'),
    realFetch: () => Promise.reject(new Error('A read under /api/ reached the real fetch.')),
  });
});

afterEach(() => restore());

describe('the reads in api/client.ts', () => {
  it('are found, a good many of them', () => {
    expect(reads.length).toBeGreaterThanOrEqual(70);
    expect(reads).toContain('/api/board');
    expect(reads).toContain('/api/issues/x/questions');
    expect(reads).toContain('/api/auth/me');
  });

  it('still include everything on the list of what is not answered', () => {
    for (const path of REFUSED) expect(reads, path).toContain(path);
  });

  it.each(reads.filter((path) => !refused(path)))('%s is answered', async (path) => {
    const res = await fetch(withRealIds(path), { headers: { Accept: 'application/json' } });
    expect([200, 204], `${path} answered ${res.status}`).toContain(res.status);
    const text = await res.text();
    if (res.status === 200) expect(() => JSON.parse(text), `${path} has a body that parses`).not.toThrow();
  });

  it.each(reads.filter(refused))('%s is refused in words', async (path) => {
    const res = await fetch(withRealIds(path));
    expect(res.status).toBe(403);
    expect(await res.json()).toEqual({ error: 'The demo does not do this.' });
  });
});
