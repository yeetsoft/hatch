import { describe, expect, it } from 'vitest';
import type { HeardName, ListMember } from '../keep/types';
import { readLine } from './readLine';

const members: ListMember[] = [
  { personId: 'u-dana', name: 'Dana Smith', role: 'member' },
  { personId: 'u-sam', name: 'Sam', role: 'member' },
  { personId: 'u-ana', name: 'Ana', role: 'owner' },
];
const names: HeardName[] = [
  { name: 'Dana Smith', personId: 'u-dana', lastHeardAt: null, count: 2 },
  { name: 'Pat Lee', personId: null, lastHeardAt: null, count: 1 },
  { name: 'Zoë', personId: null, lastHeardAt: null, count: 1 },
];

// Sunday 6 December 2026, mid-afternoon.
const sunday = new Date(2026, 11, 6, 15, 30);
const read = (line: string, today: Date = sunday, known: HeardName[] = names, who: ListMember[] = members) => readLine(line, known, who, today);

describe('a line with no marks', () => {
  it('is the title, spaces closed up, and sets nothing', () => {
    expect(read('  Buy   seed ')).toEqual({ title: 'Buy seed', today: false, needsTicket: false });
  });

  it('is empty for an empty line', () => {
    expect(read('').title).toBe('');
  });
});

describe('@ who asked', () => {
  it('sets the name as typed where nobody of that name is known', () => {
    expect(read('@jo send the deck')).toEqual({ title: 'send the deck', askedBy: { name: 'jo' }, today: false, needsTicket: false });
  });

  it('puts a member’s login behind the name', () => {
    expect(read('@Sam call')).toMatchObject({ title: 'call', askedBy: { name: 'Sam', personId: 'u-sam' } });
  });

  it('knows a member ignoring case and accents, and takes the name as the list spells it', () => {
    expect(read('@sam call').askedBy).toEqual({ name: 'Sam', personId: 'u-sam' });
    expect(read('@zoe call').askedBy).toEqual({ name: 'Zoë' });
  });

  it('takes a heard name that is no member as it is, with no login', () => {
    expect(read('@Pat water').askedBy).toEqual({ name: 'Pat' });
    expect(read('@pat lee water')).toMatchObject({ title: 'water', askedBy: { name: 'Pat Lee' } });
  });

  it('reads only at the start of a word', () => {
    expect(read('mail a@b now')).toEqual({ title: 'mail a@b now', today: false, needsTicket: false });
  });

  it('stays in the title when nothing follows it', () => {
    expect(read('ask @ later').title).toBe('ask @ later');
  });

  it('is read at the end of the line', () => {
    expect(read('send the deck @sam')).toMatchObject({ title: 'send the deck', askedBy: { name: 'Sam', personId: 'u-sam' } });
  });

  it('is read in the middle of the line, and the title closes up', () => {
    expect(read('send @sam the deck').title).toBe('send the deck');
  });

  it('is the last one where it is repeated', () => {
    expect(read('@jo @sam go')).toMatchObject({ title: 'go', askedBy: { name: 'Sam' } });
  });
});

describe('the name after a mark', () => {
  it('is taken whole when it is known', () => {
    expect(read('@dana smith send the deck')).toEqual({
      title: 'send the deck',
      askedBy: { name: 'Dana Smith', personId: 'u-dana' },
      today: false,
      needsTicket: false,
    });
  });

  it('is one word where no such name is known', () => {
    expect(read('@dana smith send the deck', sunday, [], [])).toEqual({
      title: 'smith send the deck',
      askedBy: { name: 'dana' },
      today: false,
      needsTicket: false,
    });
  });

  it('takes the longest known name when two begin the same', () => {
    const more: HeardName[] = [...names, { name: 'Dana', personId: null, lastHeardAt: null, count: 1 }];
    expect(read('@dana smith go', sunday, more).askedBy).toEqual({ name: 'Dana Smith', personId: 'u-dana' });
    expect(read('@dana go', sunday, more).askedBy).toEqual({ name: 'Dana' });
  });

  it('is not taken when only part of it follows', () => {
    expect(read('@dana ask').askedBy).toEqual({ name: 'dana' });
    expect(read('@dana ask').title).toBe('ask');
  });

  it('is taken at the end of the line', () => {
    expect(read('send the deck @dana smith')).toMatchObject({ title: 'send the deck', askedBy: { name: 'Dana Smith' } });
  });
});

describe('> and → who does it', () => {
  it.each(['>', '→'])('%s sets a member', (arrow) => {
    expect(read(`${arrow}sam water the beds`)).toEqual({
      title: 'water the beds',
      assignee: { personId: 'u-sam', name: 'Sam' },
      today: false,
      needsTicket: false,
    });
  });

  it.each(['>', '→'])('%s with a name that is no member stays in the title and sets nothing', (arrow) => {
    expect(read(`${arrow}pat water the beds`)).toEqual({ title: `${arrow}pat water the beds`, today: false, needsTicket: false });
    expect(read(`${arrow}nobody go`).assignee).toBeUndefined();
  });

  it('takes a member’s whole name', () => {
    expect(read('→dana smith go').assignee).toEqual({ personId: 'u-dana', name: 'Dana Smith' });
    expect(read('→dana smith go').title).toBe('go');
  });

  it('ignores case and accents', () => {
    expect(read('>SAM go').assignee?.personId).toBe('u-sam');
  });

  it('is read at the end of the line', () => {
    expect(read('water the beds →sam').assignee?.name).toBe('Sam');
  });

  it('does not read a > inside a word', () => {
    expect(read('a>sam b').title).toBe('a>sam b');
    expect(read('a>sam b').assignee).toBeUndefined();
  });

  it('is the last one where it is repeated', () => {
    expect(read('>sam >ana go').assignee?.name).toBe('Ana');
  });

  it('can stand beside @', () => {
    expect(read('@pat lee →sam water')).toMatchObject({ title: 'water', askedBy: { name: 'Pat Lee' }, assignee: { name: 'Sam' } });
  });
});

describe('! today', () => {
  it('on its own sets today and comes out', () => {
    expect(read('Send it !')).toEqual({ title: 'Send it', today: true, needsTicket: false });
    expect(read('! Send it').title).toBe('Send it');
  });

  it('glued to a word is the word’s own', () => {
    expect(read('Send it!')).toEqual({ title: 'Send it!', today: false, needsTicket: false });
    expect(read('!Send it').today).toBe(false);
    expect(read('Send!it now').title).toBe('Send!it now');
  });
});

describe('# needs a ticket', () => {
  it('on its own sets it and comes out', () => {
    expect(read('fix the gate #')).toEqual({ title: 'fix the gate', today: false, needsTicket: true });
  });

  it('with a number is text', () => {
    expect(read('see #123')).toEqual({ title: 'see #123', today: false, needsTicket: false });
    expect(read('fix #').needsTicket).toBe(true);
  });
});

describe('^ due', () => {
  it('reads today and tomorrow', () => {
    expect(read('a ^today').dueAt).toBe('2026-12-06');
    expect(read('a ^tomorrow').dueAt).toBe('2026-12-07');
    expect(read('a ^Tomorrow').title).toBe('a');
  });

  it('reads a day’s name in full or three letters as the next such day', () => {
    expect(read('a ^fri').dueAt).toBe('2026-12-11');
    expect(read('a ^friday').dueAt).toBe('2026-12-11');
    expect(read('a ^Mon').dueAt).toBe('2026-12-07');
    expect(read('a ^saturday').dueAt).toBe('2026-12-12');
  });

  it('counts today as the next such day', () => {
    expect(read('a ^sun').dueAt).toBe('2026-12-06');
    expect(read('a ^sunday').dueAt).toBe('2026-12-06');
  });

  it('reads a day and month either way round, in full or three letters', () => {
    expect(read('a ^12 dec').dueAt).toBe('2026-12-12');
    expect(read('a ^dec 12').dueAt).toBe('2026-12-12');
    expect(read('a ^12 december').dueAt).toBe('2026-12-12');
    expect(read('a ^December 12').dueAt).toBe('2026-12-12');
    expect(read('a ^5 Jan').dueAt).toBe('2027-01-05');
    expect(read('a ^12 dec').title).toBe('a');
  });

  it('is this year while the day is today or ahead, and next year once it is past', () => {
    expect(read('a ^6 dec').dueAt).toBe('2026-12-06');
    expect(read('a ^5 dec').dueAt).toBe('2027-12-05');
    expect(read('a ^3 mar').dueAt).toBe('2027-03-03');
  });

  it('turns the year at the end of December', () => {
    const lateDec = new Date(2026, 11, 31, 23, 50);
    expect(read('a ^31 dec', lateDec).dueAt).toBe('2026-12-31');
    expect(read('a ^1 jan', lateDec).dueAt).toBe('2027-01-01');
    expect(read('a ^tomorrow', lateDec).dueAt).toBe('2027-01-01');
    expect(read('a ^thu', lateDec).dueAt).toBe('2026-12-31');
    expect(read('a ^fri', lateDec).dueAt).toBe('2027-01-01');
    const early = new Date(2027, 0, 1, 0, 5);
    expect(read('a ^31 dec', early).dueAt).toBe('2027-12-31');
  });

  it('reads the local day, so a late evening is not tomorrow', () => {
    expect(read('a ^today', new Date(2026, 11, 6, 23, 59)).dueAt).toBe('2026-12-06');
    expect(read('a ^today', new Date(2026, 11, 6, 0, 1)).dueAt).toBe('2026-12-06');
  });

  it('reads 29 February in the next year that has one', () => {
    expect(read('a ^29 feb').dueAt).toBe('2028-02-29');
    expect(read('a ^feb 29', new Date(2027, 11, 1)).dueAt).toBe('2028-02-29');
    expect(read('a ^29 feb', new Date(2028, 0, 10)).dueAt).toBe('2028-02-29');
    expect(read('a ^29 feb', new Date(2028, 2, 1)).dueAt).toBe('2032-02-29');
  });

  it('reads a date as typed, if it is a real one', () => {
    expect(read('a ^2026-12-12').dueAt).toBe('2026-12-12');
    expect(read('a ^2030-02-28').dueAt).toBe('2030-02-28');
    expect(read('a ^2026-12-12').title).toBe('a');
  });

  it.each(['^2026-02-30', '^2026-13-01', '^2027-02-29', '^31 feb', '^feb 31', '^30 feb', '^0 dec', '^32 dec', '^soon', '^dec', '^12', '^fr', '^12 foo', '^12 12', '^2026-12'])(
    'leaves %s in the title as typed',
    (word) => {
      const reading = read(`a ${word} b`);
      expect(reading.dueAt).toBeUndefined();
      expect(reading.title).toBe(`a ${word} b`);
    },
  );

  it('a ^ on its own, or glued to the end of a word, is text', () => {
    expect(read('a ^ b').title).toBe('a ^ b');
    expect(read('a^fri').title).toBe('a^fri');
    expect(read('a^fri').dueAt).toBeUndefined();
  });

  it('is the last one where it is repeated', () => {
    expect(read('a ^mon ^fri b')).toMatchObject({ title: 'a b', dueAt: '2026-12-11' });
  });

  it('keeps the word after a date that is no month', () => {
    expect(read('a ^fri 12 now')).toMatchObject({ title: 'a 12 now', dueAt: '2026-12-11' });
  });
});

describe('every mark at once', () => {
  it('sets each field and leaves the title', () => {
    expect(read('@dana smith send the deck ^fri # ! →sam')).toEqual({
      title: 'send the deck',
      askedBy: { name: 'Dana Smith', personId: 'u-dana' },
      assignee: { personId: 'u-sam', name: 'Sam' },
      today: true,
      needsTicket: true,
      dueAt: '2026-12-11',
    });
  });

  it('is the example on the ticket', () => {
    expect(read('@dana send the deck ^fri #')).toEqual({
      title: 'send the deck',
      askedBy: { name: 'dana' },
      today: false,
      needsTicket: true,
      dueAt: '2026-12-11',
    });
  });
});

describe('a line that is marks alone', () => {
  it.each(['!', '#', '@sam', '>sam', '^fri', '@sam ! # ^fri →ana', '  ! ', '@dana smith'])('leaves no title for %j', (line) => {
    expect(read(line).title).toBe('');
  });
});
