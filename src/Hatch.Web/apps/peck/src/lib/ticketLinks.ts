import type { TodoFull, TodoTicket } from '../keep/types';

/** The tickets a todo names. A copy kept before Hatch sent any has none, and reads as none. */
export const ticketsOf = (todo: Pick<TodoFull, 'tickets'>): TodoTicket[] => todo.tickets ?? [];

/**
 * Whether a todo waits on Hatch: it is open, and some ticket it waits on has
 * not landed. One that waits on several stays waiting until the last lands. A
 * ticket the reader may not see counts the same: `waits` and `landed` hold.
 */
export const isWaiting = (todo: Pick<TodoFull, 'state' | 'tickets'>): boolean =>
  todo.state === 'open' && ticketsOf(todo).some((ticket) => ticket.waits && !ticket.landed);
