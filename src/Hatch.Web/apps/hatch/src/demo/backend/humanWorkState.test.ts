import { describe, expect, it } from 'vitest';
import type { HumanWorkState, Issue, IssueCard } from '../../types';
import { cardsOf } from './cards';
import { humanWorkStateOf } from './humanWorkState';
import { routes } from './reads/issues';
import { matchPattern } from './router';
import { createDemoState, type DemoState } from './state';

const state = createDemoState(new Date('2031-03-14T09:30:00Z'));

const READY: HumanWorkState = { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false };
const BLOCKED: HumanWorkState = { ...READY, ready: false, waitsOn: ['CAFE-9'] };

const issue = (key: string): Issue => state.issues.find((candidate) => candidate.key === key)!;

/** The sample with `over` laid on one issue, and that issue's state. */
function stateOf(key: string, over: Partial<Issue>, base: DemoState = state): HumanWorkState | null {
  const changed = { ...issue(key), ...over };
  return humanWorkStateOf(
    { ...base, issues: base.issues.map((candidate) => (candidate.key === key ? changed : candidate)) },
    changed,
  );
}

async function read(key: string): Promise<Issue> {
  const route = routes.find((candidate) => candidate.method === 'GET' && candidate.pattern === '/api/issues/:key')!;
  const params = matchPattern(route.pattern, `/api/issues/${key}`)!;
  return (await route.handle({ params, query: new URLSearchParams(), state, body: null }).json()) as Issue;
}

describe('the sample', () => {
  const card = (key: string): IssueCard => cardsOf(state).find((candidate) => candidate.key === key)!;

  it('shows one ready and one blocked human story, under a ready human epic', async () => {
    for (const [key, expected] of [['CAFE-12', READY], ['CAFE-13', READY], ['CAFE-16', BLOCKED]] as const) {
      expect(card(key).humanWorkState, key).toEqual(expected);
      expect((await read(key)).humanWorkState, key).toEqual(expected);
    }
  });

  it('answers no state on any other issue', () => {
    const answered = cardsOf(state).filter((candidate) => candidate.humanWorkState !== null);
    expect(answered.map((candidate) => candidate.key).sort()).toEqual(['CAFE-12', 'CAFE-13', 'CAFE-16']);
  });
});

describe('humanWorkStateOf', () => {
  const done = state.statuses.find((status) => status.isTerminal)!;

  it('answers null for a done or deferred human story', () => {
    // The sample has no deferred column, so one is added.
    const later = { ...done, id: 999, name: 'Later', isTerminal: false, isDeferred: true };
    expect(stateOf('CAFE-13', { statusId: done.id })).toBeNull();
    expect(stateOf('CAFE-13', { statusId: later.id }, { ...state, statuses: [...state.statuses, later] })).toBeNull();
  });

  it('answers null for work that is not a person’s own', () => {
    expect(stateOf('CAFE-13', { humanWork: 'agent' })).toBeNull();
    expect(stateOf('CAFE-13', { humanWork: 'local' })).toBeNull();
  });

  it('blocks a paused story', () => {
    expect(stateOf('CAFE-13', { priorityOwn: 'paused', priority: 'paused' })).toEqual({ ...READY, ready: false });
  });

  it('blocks a story whose start date is ahead, and no longer on the day it names', () => {
    expect(stateOf('CAFE-13', { readyAt: '2031-03-15' })).toEqual({ ...READY, ready: false, startsAt: '2031-03-15' });
    expect(stateOf('CAFE-13', { readyAt: '2031-03-14' })).toEqual(READY);
  });

  it('waits on the nearest ancestor’s open dependencies, and names that ancestor', () => {
    const held = {
      ...state,
      issues: state.issues.map((candidate) =>
        candidate.key === 'CAFE-12' ? { ...candidate, dependsOnKeys: ['CAFE-9'] } : candidate,
      ),
    };
    expect(stateOf('CAFE-13', {}, held)).toEqual({ ...BLOCKED, waitsOnFrom: 'CAFE-12' });
  });

  it('counts a dependency as met once its target is done', () => {
    const met = {
      ...state,
      issues: state.issues.map((candidate) => (candidate.key === 'CAFE-9' ? { ...candidate, statusId: done.id } : candidate)),
    };
    expect(stateOf('CAFE-16', {}, met)).toEqual(READY);
  });
});
