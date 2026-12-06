import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
import { resolveTodo } from './todoRef';

const todo = (key: string, overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key,
  title: key,
  state: 'open',
  inInbox: false,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-05T11:00:00Z',
  closedAt: null,
  linkedTicket: null,
  comments: [],
  events: [],
  ...overrides,
});

const list = (overrides: Partial<ShownList> = {}): ShownList =>
  ({
    key: 'FERN',
    myRole: 'owner',
    mark: 'a1',
    answeredAt: 0,
    list: { key: 'FERN', name: 'Chores', createdAt: '2026-12-01T00:00:00Z', members: [], myRole: 'owner' },
    full: {
      key: 'FERN',
      name: 'Chores',
      members: [],
      todayAfterKey: null,
      open: [todo('FERN-1')],
      closed: [todo('FERN-9', { state: 'done' })],
      askedByNames: [],
      mark: 'a1',
      asOf: '2026-12-05T12:00:00Z',
    },
    ...overrides,
  }) as ShownList;

describe('resolveTodo', () => {
  it('finds an open todo by its own key', () => {
    expect(resolveTodo(list(), 'FERN-1')?.key).toBe('FERN-1');
  });

  it('finds a closed todo by its own key', () => {
    expect(resolveTodo(list(), 'FERN-9')?.key).toBe('FERN-9');
  });

  it('answers undefined for a key the list holds nothing of', () => {
    expect(resolveTodo(list(), 'FERN-404')).toBeUndefined();
  });

  it('finds a todo made here, not yet sent, by the id of its make', () => {
    const made = todo('local-1', { madeHere: true });
    const withMade = list({ full: { ...list().full, open: [...list().full.open, made] } });

    expect(resolveTodo(withMade, 'local-1')?.key).toBe('local-1');
  });

  it('follows a made id to the real key once Hatch has answered, without the ref changing', () => {
    const withMadeKey = list({ madeKeys: { 'local-1': 'FERN-1' } });

    expect(resolveTodo(withMadeKey, 'local-1')?.key).toBe('FERN-1');
  });

  it('answers undefined where the made key names a todo that is gone too', () => {
    const withStaleMadeKey = list({ madeKeys: { 'local-1': 'FERN-404' } });

    expect(resolveTodo(withStaleMadeKey, 'local-1')).toBeUndefined();
  });
});
