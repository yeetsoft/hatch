import { describe, expect, it } from 'vitest';
import type { HeardName, ListMember, ShownTodo } from '../keep/types';
import { heardNames, namesStartingWith, withMeetingPeople } from './heardNames';

const members: ListMember[] = [
  { personId: 'p1', name: 'Mary Hale', role: 'owner' },
  { personId: 'p2', name: 'Abel Stone', role: 'member' },
];

const heard = (name: string, lastHeardAt: string | null, count = 1, personId: string | null = null): HeardName => ({ name, personId, lastHeardAt, count });

const todo = (asked: string | null, createdAt: string, extra: Partial<ShownTodo> = {}, personId: string | null = null) =>
  ({ key: `T${createdAt}${asked}`, askedBy: asked === null ? null : { name: asked, personId }, createdAt, ...extra }) as ShownTodo;

const names = (list: HeardName[]) => list.map((one) => one.name);

describe('heardNames', () => {
  it('keeps what Hatch said, most recent first, then members who never asked, A to Z', () => {
    const kept = [heard('Theo', '2026-12-04T09:00:00+00:00'), heard('Ruth', '2026-12-05T09:00:00+00:00')];

    expect(names(heardNames(kept, [], members, '@'))).toEqual(['Ruth', 'Theo', 'Abel Stone', 'Mary Hale']);
  });

  it('puts a name typed offline in, from the todos that carry it, before the queue has sent it', () => {
    const todos = [
      todo('Naomi', '2026-12-06T08:00:00+00:00', { madeHere: true }),
      todo('Naomi', '2026-12-06T09:00:00+00:00', { madeHere: true }, 'p9'),
    ];

    const offered = heardNames([heard('Theo', '2026-12-04T09:00:00+00:00')], todos, [], '@');

    expect(offered[0]).toEqual({ name: 'Naomi', personId: 'p9', lastHeardAt: '2026-12-06T09:00:00+00:00', count: 2 });
    expect(names(offered)).toEqual(['Naomi', 'Theo']);
  });

  it('counts a todo the answer lacks once, open or closed', () => {
    const todos = [todo('Naomi', '2026-12-01T08:00:00+00:00'), todo('Naomi', '2026-12-02T08:00:00+00:00', { state: 'done' })];

    expect(heardNames([], todos, [], '@')).toEqual([{ name: 'Naomi', personId: null, lastHeardAt: '2026-12-02T08:00:00+00:00', count: 2 }]);
  });

  it('moves a name Hatch holds only for a todo made here', () => {
    const kept = [heard('Theo', '2026-12-04T09:00:00+00:00', 3), heard('Ruth', '2026-12-03T09:00:00+00:00', 1)];
    const todos = [todo('Ruth', '2026-12-06T09:00:00+00:00', { madeHere: true }), todo('Theo', '2026-12-06T10:00:00+00:00')];

    const offered = heardNames(kept, todos, [], '@');

    expect(offered).toEqual([
      { name: 'Ruth', personId: null, lastHeardAt: '2026-12-06T09:00:00+00:00', count: 2 },
      { name: 'Theo', personId: null, lastHeardAt: '2026-12-04T09:00:00+00:00', count: 3 },
    ]);
  });

  it('does not offer a member twice, by name ignoring case or by person id', () => {
    const kept = [heard('mary hale', '2026-12-04T09:00:00+00:00', 1), heard('Abe', '2026-12-03T09:00:00+00:00', 1, 'p2')];

    expect(names(heardNames(kept, [], members, '@'))).toEqual(['mary hale', 'Abe']);
  });

  it('does not change what it was given', () => {
    const kept = [heard('Ruth', '2026-12-03T09:00:00+00:00')];

    heardNames(kept, [todo('Ruth', '2026-12-06T09:00:00+00:00', { madeHere: true })], [], '@');

    expect(kept[0].count).toBe(1);
  });

  it.each(['>', '→'] as const)('offers only members after %s, by person id or by name ignoring case', (mark) => {
    const kept = [
      heard('Theo', '2026-12-05T09:00:00+00:00'),
      heard('Someone Else', '2026-12-05T08:00:00+00:00', 1, 'p2'),
      heard('mary hale', '2026-12-04T09:00:00+00:00'),
    ];

    expect(names(heardNames(kept, [], members, mark))).toEqual(['Someone Else', 'mary hale']);
  });

  it('leaves a name no todo has heard to the person: nothing is offered for it until a todo carries it', () => {
    const typed = 'Zed';
    const kept = [heard('Theo', null, 0)];

    expect(names(heardNames(kept, [], [], '@'))).not.toContain(typed);
    expect(names(heardNames(kept, [todo(typed, '2026-12-06T09:00:00+00:00', { madeHere: true })], [], '@'))).toContain(typed);
  });

  it('reads no kept answer as none', () => {
    expect(names(heardNames(undefined, [], members, '@'))).toEqual(['Abel Stone', 'Mary Hale']);
  });
});

describe('namesStartingWith', () => {
  const all = ['Mary Hale', 'Théo', 'Marcus', 'Amara', 'Marta', 'Marlon', 'Marek', 'Mario'].map((name) => heard(name, null, 0));

  it('keeps names that begin with the letters, accents and capitals aside, in the order given', () => {
    expect(namesStartingWith(all, 'MAR')).toEqual(['Mary Hale', 'Marcus', 'Marta', 'Marlon', 'Marek', 'Mario']);
    expect(namesStartingWith(all, 'theo')).toEqual(['Théo']);
  });

  it('offers the first six with nothing typed', () => {
    expect(namesStartingWith(all, '')).toEqual(['Mary Hale', 'Théo', 'Marcus', 'Amara', 'Marta', 'Marlon']);
  });

  it('matches the start of the name, not the middle', () => {
    expect(namesStartingWith(all, 'ale')).toEqual([]);
  });
});

describe('withMeetingPeople', () => {
  const heard = (name: string, personId: string | null = null): HeardName => ({ name, personId, lastHeardAt: '2026-12-01T09:00:00Z', count: 2 });

  it('puts the people at the meeting first, in the order they were added, and the rest after, as they were', () => {
    const names = withMeetingPeople([heard('Mary'), heard('Theo'), heard('Zoe')], [{ name: 'Zoe' }, { name: 'Dana', personId: 'p1' }]);

    expect(names.map((one) => one.name)).toEqual(['Zoe', 'Dana', 'Mary', 'Theo']);
  });

  it('keeps the entry the list has for a person it has heard, ignoring case and accents', () => {
    const names = withMeetingPeople([heard('Zoë', 'p9')], [{ name: 'zoe' }]);

    expect(names).toEqual([heard('Zoë', 'p9')]);
  });

  it('adds a person never heard as a name with no history, carrying the login they were added with', () => {
    expect(withMeetingPeople([], [{ name: 'Dana', personId: 'p1' }, { name: 'Theo' }])).toEqual([
      { name: 'Dana', personId: 'p1', lastHeardAt: null, count: 0 },
      { name: 'Theo', personId: null, lastHeardAt: null, count: 0 },
    ]);
  });

  it('changes nothing with nobody at the meeting', () => {
    const names = [heard('Mary')];
    expect(withMeetingPeople(names, [])).toEqual(names);
  });
});
