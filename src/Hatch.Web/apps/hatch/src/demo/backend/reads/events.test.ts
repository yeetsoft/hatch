import { describe, expect, it } from 'vitest';
import type { IssueEvent } from '../../../types';
import { blankState, before, COLUMN, issuesOf, MINUTE, readFrom } from './smallState';

function event(id: number, agoMs: number, over: Partial<IssueEvent> = {}): IssueEvent {
  return { id, actor: 'Ada', kind: 'commented', payload: null, at: before(agoMs), ...over };
}

const state = {
  ...blankState(),
  issues: issuesOf([{ key: 'V-1', type: 'task', title: 'One', statusId: COLUMN.todo }]),
  // Newest first, as the API holds them - but written here out of order, as the sample may be.
  events: {
    'V-1': [event(1, 50 * MINUTE), event(3, 10 * MINUTE), event(2, 30 * MINUTE)],
  },
};

describe('GET /api/issues/:key/events', () => {
  it('sorts newest first by at, even where the sample did not', async () => {
    const { body } = await readFrom<IssueEvent[]>(state, '/api/issues/V-1/events');
    expect(body.map((e) => e.id)).toEqual([3, 2, 1]);
  });

  it('answers 404 off an issue that does not exist', async () => {
    const { status } = await readFrom<IssueEvent[]>(state, '/api/issues/V-9/events');
    expect(status).toBe(404);
  });

  it('pages by limit, and before reads only what sorts after that id', async () => {
    const first = await readFrom<IssueEvent[]>(state, '/api/issues/V-1/events?limit=2');
    expect(first.body.map((e) => e.id)).toEqual([3, 2]);

    const rest = await readFrom<IssueEvent[]>(state, '/api/issues/V-1/events?before=2');
    expect(rest.body.map((e) => e.id)).toEqual([1]);
  });

  it('answers 400 off a before that names none of this issue\'s events', async () => {
    const { status, body } = await readFrom<{ error: string }>(state, '/api/issues/V-1/events?before=999');
    expect(status).toBe(400);
    expect(body.error).toContain('before names one of this issue\'s events');
  });

  it('narrows to the kinds named, repeated', async () => {
    const withKind = {
      ...state,
      events: { 'V-1': [event(1, 10 * MINUTE, { kind: 'held' }), event(2, 5 * MINUTE, { kind: 'resumed' })] },
    };
    const { body } = await readFrom<IssueEvent[]>(withKind, '/api/issues/V-1/events?kind=held');
    expect(body.map((e) => e.id)).toEqual([1]);
  });

  it('answers 400 off a limit outside 1 to 500', async () => {
    const low = await readFrom<{ error: string }>(state, '/api/issues/V-1/events?limit=0');
    expect(low.status).toBe(400);
    const high = await readFrom<{ error: string }>(state, '/api/issues/V-1/events?limit=501');
    expect(high.status).toBe(400);
  });

  it('answers 400 off a text that is neither full nor left out', async () => {
    const { status } = await readFrom<{ error: string }>(state, '/api/issues/V-1/events?text=brief');
    expect(status).toBe(400);
  });

  it('cuts a long redescribed from/to to 280 characters and marks it cut, unless text=full', async () => {
    const long = 'x'.repeat(300);
    const withEdit = {
      ...state,
      events: { 'V-1': [event(1, 10 * MINUTE, { kind: 'redescribed', payload: { from: 'short', to: long } })] },
    };
    const cut = await readFrom<IssueEvent[]>(withEdit, '/api/issues/V-1/events');
    expect(cut.body[0].payload).toEqual({ from: 'short', to: 'x'.repeat(280), cut: true });

    const full = await readFrom<IssueEvent[]>(withEdit, '/api/issues/V-1/events?text=full');
    expect(full.body[0].payload).toEqual({ from: 'short', to: long });
  });

  it('leaves a short respecified value, and any other kind, uncut', async () => {
    const withEdit = {
      ...state,
      events: { 'V-1': [event(1, 10 * MINUTE, { kind: 'respecified', payload: { from: 'a', to: 'b' } })] },
    };
    const { body } = await readFrom<IssueEvent[]>(withEdit, '/api/issues/V-1/events');
    expect(body[0].payload).toEqual({ from: 'a', to: 'b' });
  });
});
