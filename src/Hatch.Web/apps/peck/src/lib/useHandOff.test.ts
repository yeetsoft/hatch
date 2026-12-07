import { describe, expect, it } from 'vitest';
import type { ListMember } from '../keep/types';
import { agentHasTodo, askNote, canAskAgent, handedTo, otherMembers } from './useHandOff';
import { myAgent } from './myAgent';

const members: ListMember[] = [
  { personId: 'p1', name: 'Mary', role: 'owner', agent: 'Barn Helper', agentId: 'k1' },
  { personId: 'p2', name: 'Theo', role: 'member', agent: 'Shed Helper', agentId: null },
];
const agent = myAgent(members, 'Mary');

describe('the people and the agent a todo can go to', () => {
  it('keeps the person out of the people, and the agent is no member', () => {
    expect(otherMembers({ members }, 'Mary').map((member) => member.name)).toEqual(['Theo']);
  });

  it('has an agent where the owner has let one in, even where nobody else is on the list', () => {
    const alone = [members[0]];

    expect(otherMembers({ members: alone }, 'Mary')).toEqual([]);
    expect(myAgent(alone, 'Mary')).toEqual({ id: 'k1', name: 'Barn Helper' });
  });
});

describe('a todo the agent has', () => {
  it('is the agent’s where the assignee is its key', () => {
    expect(agentHasTodo({ assignee: { kind: 'key', id: 'k1', name: 'Barn Helper' } }, agent)).toBe(true);
  });

  it('is not, for a person, another key, nobody, no todo or no agent', () => {
    expect(agentHasTodo({ assignee: { kind: 'person', id: 'k1', name: 'Theo' } }, agent)).toBe(false);
    expect(agentHasTodo({ assignee: { kind: 'key', id: 'k2', name: 'Shed Helper' } }, agent)).toBe(false);
    expect(agentHasTodo({ assignee: null }, agent)).toBe(false);
    expect(agentHasTodo(undefined, agent)).toBe(false);
    expect(agentHasTodo({ assignee: { kind: 'key', id: 'k1', name: 'Barn Helper' } }, null)).toBe(false);
  });
});

describe('asking the agent is offered', () => {
  it('for an open todo the agent does not have, where there is an agent', () => {
    expect(canAskAgent({ state: 'open', assignee: null }, agent)).toBe(true);
  });

  it('not for a closed todo, a todo the agent already has, or with no agent', () => {
    expect(canAskAgent({ state: 'done', assignee: null }, agent)).toBe(false);
    expect(canAskAgent({ state: 'open', assignee: { kind: 'key', id: 'k1', name: 'Barn Helper' } }, agent)).toBe(false);
    expect(canAskAgent({ state: 'open', assignee: null }, null)).toBe(false);
    expect(canAskAgent(undefined, agent)).toBe(false);
  });
});

describe('askNote', () => {
  it('trims what is typed', () => {
    expect(askNote('  Seed is in the shed \n')).toBe('Seed is in the shed');
  });

  it('sends no note for nothing typed, or blank spaces', () => {
    expect(askNote(undefined)).toBeUndefined();
    expect(askNote('')).toBeUndefined();
    expect(askNote('   ')).toBeUndefined();
  });
});

describe('Undo’s words after a hand-off', () => {
  it('say Handed to your agent for the agent, whatever its name', () => {
    expect(handedTo({ kind: 'key', id: 'k1' }, members, agent)).toBe('Handed to your agent');
  });

  it('say Handed to and the person’s name for a person', () => {
    expect(handedTo({ kind: 'person', id: 'p2' }, members, agent)).toBe('Handed to Theo');
  });

  it('say nothing for a recipient the list no longer has', () => {
    expect(handedTo({ kind: 'key', id: 'k9' }, members, agent)).toBeNull();
    expect(handedTo({ kind: 'key', id: 'k1' }, members, null)).toBeNull();
    expect(handedTo({ kind: 'person', id: 'p9' }, members, agent)).toBeNull();
  });
});
