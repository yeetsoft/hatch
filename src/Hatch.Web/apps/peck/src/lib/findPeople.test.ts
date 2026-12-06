import { describe, expect, it } from 'vitest';
import { findPeople } from './findPeople';

const people = [
  { id: '1', name: 'Mary Hale' },
  { id: '2', name: 'Théo Park' },
  { id: '3', name: 'Marcus Vale' },
  { id: '4', name: 'Bo Lin' },
];

describe('findPeople', () => {
  it('finds part of a name, in any case, in name order', () => {
    expect(findPeople(people, [], 'MAR').map((p) => p.name)).toEqual(['Marcus Vale', 'Mary Hale']);
    expect(findPeople(people, [], 'ale').map((p) => p.name)).toEqual(['Marcus Vale', 'Mary Hale']);
  });

  it('ignores accents on either side', () => {
    expect(findPeople(people, [], 'theo').map((p) => p.id)).toEqual(['2']);
    expect(findPeople(people, [], 'Théo').map((p) => p.id)).toEqual(['2']);
  });

  it('leaves out people already in the list', () => {
    expect(findPeople(people, ['1'], 'mar').map((p) => p.id)).toEqual(['3']);
  });

  it('finds nobody for nothing typed', () => {
    expect(findPeople(people, [], '')).toEqual([]);
    expect(findPeople(people, [], '   ')).toEqual([]);
  });

  it('shows no more than six', () => {
    const many = Array.from({ length: 10 }, (_, at) => ({ id: String(at), name: `Person ${at}` }));
    expect(findPeople(many, [], 'person')).toHaveLength(6);
  });
});
