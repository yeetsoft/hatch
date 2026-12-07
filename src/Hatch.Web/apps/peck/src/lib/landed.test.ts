import { describe, expect, it } from 'vitest';
import type { ShownTodo, TodoTicket } from '../keep/types';
import { HIDDEN_LANDED_WORDS, landedBannerWords, landedCardWords, landedOf, landedWords } from './landed';

const ticket = (overrides: Partial<TodoTicket> = {}): TodoTicket => ({
  key: 'HA-12',
  title: 'Mend the gate',
  column: 'Review',
  landed: true,
  waits: true,
  place: 4,
  places: 5,
  ...overrides,
});

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key: 'A',
  title: 'Tell the gardeners',
  state: 'open',
  inInbox: true,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  tickets: [ticket()],
  comments: [],
  events: [],
  ...overrides,
});

describe('landedOf', () => {
  it('marks an inbox todo whose waited ticket has landed', () => {
    expect(landedOf(todo())).toMatchObject({ kind: 'landed', hidden: false, ticket: { key: 'HA-12' } });
  });

  it('reads shelved where the ticket is on the shelf', () => {
    expect(landedOf(todo({ tickets: [ticket({ place: 0, column: 'Parked' })] }))?.kind).toBe('shelved');
  });

  it('reads landed for an old copy that has no count of columns', () => {
    expect(landedOf(todo({ tickets: [ticket({ place: undefined, places: undefined })] }))?.kind).toBe('landed');
  });

  it('is not there once the todo is placed or closed', () => {
    expect(landedOf(todo({ inInbox: false }))).toBeNull();
    expect(landedOf(todo({ state: 'done', inInbox: false }))).toBeNull();
    expect(landedOf(todo({ state: 'dropped', inInbox: false }))).toBeNull();
  });

  it('goes when the ticket is reopened, with nothing to undo', () => {
    expect(landedOf(todo({ tickets: [ticket({ landed: false, column: 'In Progress', place: 3 })] }))).toBeNull();
  });

  it('is not there for a todo that waits on nothing', () => {
    expect(landedOf(todo({ tickets: [] }))).toBeNull();
    expect(landedOf(todo({ tickets: [ticket({ waits: false })] }))).toBeNull();
  });

  it('waits for the last of several tickets, and takes its words from the first it waits on', () => {
    expect(landedOf(todo({ tickets: [ticket(), ticket({ key: 'HA-13', landed: false })] }))).toBeNull();
    expect(landedOf(todo({ tickets: [ticket({ waits: false, key: 'HA-1' }), ticket(), ticket({ key: 'HA-13', title: 'Paint it' })] }))?.ticket.key).toBe('HA-12');
  });

  it('is not there while a ticket is still to be filed', () => {
    expect(landedOf(todo({ filing: { project: 'HA', type: 'story' } }))).toBeNull();
  });

  it('says when it came back: its last inbox change, else when it was made', () => {
    const events = [
      { id: 1, actor: 'Mary', kind: 'inbox_changed', payload: { to: null }, at: '2026-12-02T09:00:00Z' },
      { id: 2, actor: 'Hatch', kind: 'inbox_changed', payload: { to: 'x', reason: 'landed' }, at: '2026-12-04T09:00:00Z' },
      { id: 3, actor: 'Mary', kind: 'retitled', payload: null, at: '2026-12-05T09:00:00Z' },
    ];
    expect(landedOf(todo({ events }))?.since).toBe(Date.parse('2026-12-04T09:00:00Z'));
    expect(landedOf(todo())?.since).toBe(Date.parse('2026-12-01T09:00:00Z'));
  });

  it('marks a hidden ticket as landed, never shelved', () => {
    const hidden = landedOf(todo({ tickets: [ticket({ key: '', title: '', column: '', place: 0 })] }));
    expect(hidden).toMatchObject({ kind: 'landed', hidden: true });
  });
});

describe('landedWords', () => {
  it('names the key, title and column', () => {
    expect(landedWords(landedOf(todo())!)).toBe('Landed: HA-12, Mend the gate, Review');
  });

  it('says Shelved for a ticket on the shelf', () => {
    expect(landedWords(landedOf(todo({ tickets: [ticket({ place: 0, column: 'Parked' })] }))!)).toBe('Shelved: HA-12, Mend the gate, Parked');
  });

  it('gives no key, title or column for a hidden ticket', () => {
    const words = landedWords(landedOf(todo({ tickets: [ticket({ key: '', title: '', column: '' })] }))!);
    expect(words).toBe(HIDDEN_LANDED_WORDS);
    expect(words).toBe('A ticket landed');
  });
});

describe('landedBannerWords', () => {
  it('is empty where nothing landed', () => {
    expect(landedBannerWords(0)).toBe('');
  });

  it('counts, singular and plural', () => {
    expect(landedBannerWords(1)).toBe('1 ticket landed');
    expect(landedBannerWords(2)).toBe('2 tickets landed');
  });

  it('adds how many were shelved', () => {
    expect(landedBannerWords(2, 1)).toBe('2 tickets landed · 1 shelved');
  });
});

describe('landedCardWords', () => {
  it('says to tell whoever asked, by name where the todo says who', () => {
    expect(landedCardWords(todo({ askedBy: { name: 'Mary', personId: null } }), ticket())).toBe('Tell Mary it landed.');
    expect(landedCardWords(todo(), ticket())).toBe('Tell whoever asked it landed.');
  });

  it('says the ticket was shelved for one on the shelf', () => {
    expect(landedCardWords(todo(), ticket({ place: 0 }))).toBe('This ticket was shelved.');
  });

  it('stays after the todo is placed, and goes when it is closed or the ticket reopens', () => {
    expect(landedCardWords(todo({ inInbox: false }), ticket())).toBe('Tell whoever asked it landed.');
    expect(landedCardWords(todo({ state: 'done' }), ticket())).toBe('');
    expect(landedCardWords(todo(), ticket({ landed: false }))).toBe('');
    expect(landedCardWords(todo(), ticket({ waits: false }))).toBe('');
  });
});
