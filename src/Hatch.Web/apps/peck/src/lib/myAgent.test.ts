import { describe, expect, it } from 'vitest';
import { myAgent } from './myAgent';

const members = [
  { personId: 'p1', name: 'Mary', role: 'owner', agent: 'Barn Helper', agentId: 'k1' },
  { personId: 'p2', name: 'Theo', role: 'member', agent: 'Shed Helper', agentId: null },
];

describe('myAgent', () => {
  it("answers the owner's agent, by the owner's name", () => {
    expect(myAgent(members, 'Mary')).toEqual({ id: 'k1', name: 'Barn Helper' });
  });

  it("never reads somebody else's agent", () => {
    expect(myAgent(members, 'Theo')).toBeNull();
  });

  it('is null without the id, without the name, or without the owner', () => {
    expect(myAgent([{ personId: 'p1', name: 'Mary', role: 'owner', agent: 'Barn Helper' }], 'Mary')).toBeNull();
    expect(myAgent([{ personId: 'p1', name: 'Mary', role: 'owner', agentId: 'k1' }], 'Mary')).toBeNull();
    expect(myAgent(members, 'Ana')).toBeNull();
    expect(myAgent(members, undefined)).toBeNull();
  });

  it('is null for a copy kept before agents, and for no list', () => {
    expect(myAgent([{ personId: 'p1', name: 'Mary', role: 'owner' }], 'Mary')).toBeNull();
    expect(myAgent(null, 'Mary')).toBeNull();
  });
});
