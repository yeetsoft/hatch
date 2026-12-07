import { describe, expect, it } from 'vitest';
import { NOBODY } from './askedByChoices';
import { whoChoices, whoDoesIt } from './whoChoices';

const members = [
  { personId: 'p1', name: 'Mary', role: 'owner' },
  { personId: 'p2', name: 'Theo', role: 'member' },
];

describe('whoChoices', () => {
  it('says You for the owner, names the others, and ends with Nobody', () => {
    expect(whoChoices(members, null, 'Mary').map((choice) => choice.label)).toEqual(['You', 'Theo', 'Nobody']);
  });

  it('marks who has the todo', () => {
    const choices = whoChoices(members, { kind: 'person', id: 'p2', name: 'Theo' }, 'Mary');

    expect(choices.filter((choice) => choice.current).map((choice) => choice.id)).toEqual(['p2']);
  });

  it('marks Nobody for a todo nobody has', () => {
    expect(whoChoices(members, null).find((choice) => choice.current)?.id).toBe(NOBODY);
  });
});

describe('whoDoesIt', () => {
  it('says You, a name, or Nobody yet', () => {
    expect(whoDoesIt({ kind: 'person', id: 'p1', name: 'Mary' }, 'Mary')).toBe('You');
    expect(whoDoesIt({ kind: 'person', id: 'p2', name: 'Theo' }, 'Mary')).toBe('Theo');
    expect(whoDoesIt(null, 'Mary')).toBe('Nobody yet');
  });

  it("reads Your agent has it for the owner's own agent, and any other key by its name", () => {
    expect(whoDoesIt({ kind: 'key', id: 'k1', name: 'Barn Helper' }, 'Mary', 'k1')).toBe('Your agent has it');
    expect(whoDoesIt({ kind: 'key', id: 'k2', name: 'Shed Helper' }, 'Mary', 'k1')).toBe('Shed Helper');
    expect(whoDoesIt({ kind: 'key', id: 'k1', name: 'Barn Helper' }, 'Mary')).toBe('Barn Helper');
    expect(whoDoesIt({ kind: 'person', id: 'k1', name: 'Theo' }, 'Mary', 'k1')).toBe('Theo');
  });
});
