import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { noteReading } from './noteReading';

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({ key: 'A-1', title: 'Buy seed', askedBy: null, assignee: null, dueAt: null, ...overrides }) as ShownTodo;

describe('noteReading', () => {
  it('reads a todo that sets nothing as a reading that sets nothing', () => {
    expect(noteReading(todo(), false)).toEqual({ title: 'Buy seed', today: false, needsTicket: false });
  });

  it('carries who asked, with the login where there is one', () => {
    expect(noteReading(todo({ askedBy: { name: 'Dana', personId: 'p1' } }), false).askedBy).toEqual({ name: 'Dana', personId: 'p1' });
    expect(noteReading(todo({ askedBy: { name: 'Theo', personId: null } }), false).askedBy).toEqual({ name: 'Theo' });
  });

  it('carries a person who does it, and never another kind of assignee', () => {
    expect(noteReading(todo({ assignee: { kind: 'person', id: 'p2', name: 'Mary' } }), false).assignee).toEqual({ personId: 'p2', name: 'Mary' });
    expect(noteReading(todo({ assignee: { kind: 'runner', id: 'r', name: 'Bot' } }), false).assignee).toBeUndefined();
  });

  it('carries the due day, the ticket and today', () => {
    expect(noteReading(todo({ dueAt: '2026-12-11', needsTicket: true }), true)).toMatchObject({ dueAt: '2026-12-11', needsTicket: true, today: true });
  });
});
