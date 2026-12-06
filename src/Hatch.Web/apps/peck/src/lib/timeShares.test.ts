import { describe, expect, it } from 'vitest';
import { timeOf } from './timeShares';

describe('timeOf', () => {
  it('reads a missing field as no time', () => {
    expect(timeOf({})).toEqual({ total: 0, people: [] });
  });

  it('keeps the order Hatch sent and drops a person with no seconds', () => {
    const result = timeOf({
      countedSeconds: 900,
      countedByPerson: [
        { personId: 'p2', name: 'Theo', countedSeconds: 600 },
        { personId: 'p1', name: 'Mary', countedSeconds: 300 },
        { personId: 'p3', name: 'Ana', countedSeconds: 0 },
      ],
    });

    expect(result.total).toBe(900);
    expect(result.people.map((person) => person.personId)).toEqual(['p2', 'p1']);
  });

  it('calls the owner You, anyone else by name, and a person who is gone by a plain phrase', () => {
    const { people } = timeOf(
      {
        countedSeconds: 90,
        countedByPerson: [
          { personId: 'p1', name: 'Mary', countedSeconds: 30 },
          { personId: 'p2', name: 'Theo', countedSeconds: 30 },
          { personId: 'p3', name: null, countedSeconds: 30 },
        ],
      },
      'Mary',
    );

    expect(people.map((person) => person.label)).toEqual(['You', 'Theo', 'Someone who has left']);
  });
});
