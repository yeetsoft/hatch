import { describe, expect, it } from 'vitest';
import type { TodoFull, TodoTicket } from '../keep/types';
import { isWaiting, ticketsOf } from './ticketLinks';

const ticket = (overrides: Partial<TodoTicket> = {}): TodoTicket => ({ key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: true, ...overrides });
const todo = (tickets: TodoTicket[], state: TodoFull['state'] = 'open'): Pick<TodoFull, 'state' | 'tickets'> => ({ state, tickets });

describe('isWaiting', () => {
  it('is true for an open todo that waits on a ticket not landed', () => {
    expect(isWaiting(todo([ticket()]))).toBe(true);
  });

  it('is false once the ticket has landed', () => {
    expect(isWaiting(todo([ticket({ landed: true })]))).toBe(false);
  });

  it('is false for a plain link, which names a ticket and waits on none', () => {
    expect(isWaiting(todo([ticket({ waits: false })]))).toBe(false);
  });

  it('holds while any of several tickets is open, and lets go when the last lands', () => {
    expect(isWaiting(todo([ticket({ landed: true }), ticket({ key: 'HA-2' })]))).toBe(true);
    expect(isWaiting(todo([ticket({ landed: true }), ticket({ key: 'HA-2', landed: true })]))).toBe(false);
  });

  it('holds for a ticket the reader may not see, whose waits and landed still stand', () => {
    expect(isWaiting(todo([ticket({ key: '', title: '', column: '' })]))).toBe(true);
    expect(isWaiting(todo([ticket({ key: '', title: '', column: '', landed: true })]))).toBe(false);
  });

  it('is false for a todo that is done or dropped', () => {
    expect(isWaiting(todo([ticket()], 'done'))).toBe(false);
    expect(isWaiting(todo([ticket()], 'dropped'))).toBe(false);
  });

  it('reads a copy kept before tickets were sent as none', () => {
    const old = { state: 'open' } as Pick<TodoFull, 'state' | 'tickets'>;

    expect(ticketsOf(old)).toEqual([]);
    expect(isWaiting(old)).toBe(false);
  });
});
