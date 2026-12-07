import { describe, expect, it } from 'vitest';
import type { ListMember, TodoFull } from '../keep/types';
import { agentHolder, agentWords, heldSince, ownAgentHas } from './agentOf';

const members: ListMember[] = [
  { personId: 'p1', name: 'Mary Peck', role: 'owner', agent: 'mary-agent' },
  { personId: 'p2', name: 'Sam', role: 'member', agent: null },
  { personId: 'p3', name: 'Ola', role: 'member' },
];

const byKey = { kind: 'key', id: 'k1', name: 'mary-agent' };

describe('agentHolder', () => {
  it('is the member whose agent has the todo', () => {
    expect(agentHolder({ assignee: byKey }, members)?.name).toBe('Mary Peck');
  });

  it('is nobody for a todo a person or nobody has', () => {
    expect(agentHolder({ assignee: { kind: 'person', id: 'p1', name: 'Mary Peck' } }, members)).toBeUndefined();
    expect(agentHolder({ assignee: null }, members)).toBeUndefined();
  });

  it('is nobody for a key that is no member’s agent, and for members with no agent', () => {
    expect(agentHolder({ assignee: { kind: 'key', id: 'k9', name: 'stray' } }, members)).toBeUndefined();
    expect(agentHolder({ assignee: { kind: 'key', id: 'k9', name: 'null' } }, members)).toBeUndefined();
  });
});

describe('ownAgentHas', () => {
  it('is true only where the holder is the reader', () => {
    expect(ownAgentHas({ assignee: byKey }, members, 'Mary Peck')).toBe(true);
    expect(ownAgentHas({ assignee: byKey }, members, 'Sam')).toBe(false);
  });

  it('is false before the reader is known', () => {
    expect(ownAgentHas({ assignee: byKey }, members, undefined)).toBe(false);
  });
});

describe('agentWords', () => {
  it('says Your agent for the reader’s and the name’s agent for anyone else’s', () => {
    expect(agentWords(members[0]!, 'Mary Peck')).toBe('Your agent');
    expect(agentWords(members[0]!, 'Sam')).toBe('Mary Peck’s agent');
  });
});

describe('heldSince', () => {
  const base: Pick<TodoFull, 'given' | 'events' | 'createdAt'> = { given: null, events: [], createdAt: '2026-12-01T09:00:00Z' };
  const event = (at: string, to: unknown) => ({ id: 1, actor: 'x', kind: 'assignee_changed', payload: { to }, at });

  it('is the hand-over’s own time where the todo has one', () => {
    const given = { by: { kind: 'person', id: 'p1', name: 'Mary Peck' }, at: '2026-12-03T10:00:00Z', commentId: null };
    expect(heldSince({ ...base, given })).toBe('2026-12-03T10:00:00Z');
  });

  it('is the newest event that gave it to a key otherwise', () => {
    const events = [
      event('2026-12-02T10:00:00Z', { kind: 'key' }),
      event('2026-12-04T10:00:00Z', { kind: 'key' }),
      event('2026-12-05T10:00:00Z', { kind: 'person' }),
    ];
    expect(heldSince({ ...base, events })).toBe('2026-12-04T10:00:00Z');
  });

  it('is when the todo was made where nothing says more', () => {
    expect(heldSince(base)).toBe('2026-12-01T09:00:00Z');
  });
});
