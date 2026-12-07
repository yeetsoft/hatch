import { describe, expect, it } from 'vitest';
import { addNote, addPerson, asker, begin, minutesIn, suggestedName, toggleAsking } from './meeting';

const AT = Date.UTC(2026, 11, 6, 9, 0);

describe('begin', () => {
  it('opens with nobody, nobody asking and no notes, and trims the name', () => {
    expect(begin('AAA', '  Fernhill weekly ', AT)).toEqual({ list: 'AAA', name: 'Fernhill weekly', startedAt: AT, people: [], asking: null, notes: [] });
  });
});

describe('addPerson', () => {
  it('adds the person and makes them the one asking', () => {
    const next = addPerson(begin('AAA', 'M', AT), { name: 'Dana', personId: 'p1' });

    expect(next.people).toEqual([{ name: 'Dana', personId: 'p1' }]);
    expect(next.asking).toBe('Dana');
  });

  it('keeps a new name without a login as just the name', () => {
    expect(addPerson(begin('AAA', 'M', AT), { name: ' Theo ' }).people).toEqual([{ name: 'Theo' }]);
  });

  it('does not add a name twice, ignoring case and accents, but chooses that person', () => {
    const two = addPerson(addPerson(begin('AAA', 'M', AT), { name: 'Zoë' }), { name: 'Dana' });
    const again = addPerson(two, { name: 'zoe', personId: 'p9' });

    expect(again.people).toEqual([{ name: 'Zoë', personId: 'p9' }, { name: 'Dana' }]);
    expect(again.asking).toBe('Zoë');
  });

  it('ignores a blank name', () => {
    const start = begin('AAA', 'M', AT);
    expect(addPerson(start, { name: '   ' })).toBe(start);
  });
});

describe('toggleAsking', () => {
  const two = addPerson(addPerson(begin('AAA', 'M', AT), { name: 'Dana' }), { name: 'Theo' });

  it('makes a tapped person the one asking, until another is tapped', () => {
    const dana = toggleAsking(two, 'Dana');
    expect(dana.asking).toBe('Dana');
    expect(toggleAsking(dana, 'Theo').asking).toBe('Theo');
  });

  it('chooses nobody when the chosen person is tapped again', () => {
    expect(toggleAsking(toggleAsking(two, 'Dana'), 'Dana').asking).toBeNull();
  });

  it('changes nothing for a name that is not there', () => {
    expect(toggleAsking(two, 'Nobody')).toBe(two);
  });
});

describe('asker', () => {
  it('is the person chosen, with their login, or undefined', () => {
    const one = addPerson(begin('AAA', 'M', AT), { name: 'Dana', personId: 'p1' });
    expect(asker(one)).toEqual({ name: 'Dana', personId: 'p1' });
    expect(asker(toggleAsking(one, 'Dana'))).toBeUndefined();
  });
});

describe('addNote', () => {
  it('puts a line on the end', () => {
    const next = addNote(addNote(begin('AAA', 'M', AT), { id: 'a', at: AT, title: 'One' }), { id: 'b', at: AT + 1, title: 'Two' });
    expect(next.notes.map((note) => note.id)).toEqual(['a', 'b']);
  });
});

describe('an again note', () => {
  it('carries the todo it counted, and keeps notes without one as they were', () => {
    const next = addNote(addNote(begin('AAA', 'M', AT), { id: 'a', at: AT, title: 'One' }), { id: 'b', at: AT + 1, title: 'One again', again: { todo: 'AAA-1' } });
    expect(next.notes[0]).toEqual({ id: 'a', at: AT, title: 'One' });
    expect(next.notes[1].again).toEqual({ todo: 'AAA-1' });
  });
});

describe('minutesIn', () => {
  it('counts whole minutes, rounded down, never below nothing', () => {
    const meeting = begin('AAA', 'M', AT);
    expect(minutesIn(meeting, AT + 59_999)).toBe(0);
    expect(minutesIn(meeting, AT + 61 * 60_000)).toBe(61);
    expect(minutesIn(meeting, AT - 5000)).toBe(0);
  });
});

describe('suggestedName', () => {
  it('is the list’s name and the day', () => {
    expect(suggestedName('Fernhill', new Date(2026, 11, 6, 9))).toBe('Fernhill 6 Dec');
    expect(suggestedName('Fernhill', new Date(2026, 0, 31, 23))).toBe('Fernhill 31 Jan');
  });
});
