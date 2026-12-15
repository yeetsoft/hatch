import { describe, expect, it } from 'vitest';
import type { MonthTicket } from '../keep/monthTickets';
import { settle, type MonthTicketsState } from './useMonthTickets';

const tickets: MonthTicket[] = [{ key: 'HA-1', title: 'One', type: 'Task', column: 'To Do', landed: false, days: ['2026-11-03'] }];
const drawn: MonthTicketsState = { kind: 'ready', tickets, hidden: 1 };

describe('settle', () => {
  it('draws what was read, with the count hidden', () => {
    expect(settle({ kind: 'loading' }, { kind: 'ok', tickets, hidden: 1 })).toEqual(drawn);
    expect(settle(drawn, { kind: 'ok', tickets: [], hidden: 0 })).toEqual({ kind: 'ready', tickets: [], hidden: 0 });
  });

  it('keeps a month drawn through a read that brings none back', () => {
    for (const kind of ['no-signal', 'failed', 'signed-out'] as const) {
      expect(settle(drawn, { kind })).toBe(drawn);
      expect(settle({ kind: 'loading' }, { kind })).toEqual({ kind });
    }
  });
});
