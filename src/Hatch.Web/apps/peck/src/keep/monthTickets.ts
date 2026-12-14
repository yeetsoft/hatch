import type { Api } from './api';

/** What `GET /api/me/work-sessions/tickets` is asked for: a month as `YYYY-MM`, and the offset (minutes east of UTC) that reads its days. */
export type MonthTicketsQuery = { month: string; offsetMinutes: number };

/**
 * A ticket the month's sessions name, as Hatch reads it for the person. `days` are `YYYY-MM-DD`, oldest first, of the
 * sessions that name it. A ticket the person may not see is never named: it is counted in `hidden`.
 */
export type MonthTicket = { key: string; title: string; type: string; column: string; landed: boolean; days: string[] };

export type MonthTicketsResult =
  | { kind: 'ok'; tickets: MonthTicket[]; hidden: number }
  /** The browser says offline, or Hatch could not be reached. */
  | { kind: 'no-signal' }
  | { kind: 'signed-out' }
  /** Hatch answered and it was not an answer to read. */
  | { kind: 'failed' };

/** One ticket of the answer, or undefined where it is not a ticket this phone can read. `null` for a `days` that is not a list of strings. */
function ticketIn(value: unknown): MonthTicket | undefined | null {
  if (typeof value !== 'object' || value === null) return undefined;
  const { key, title, type, column, landed, days } = value as { key?: unknown; title?: unknown; type?: unknown; column?: unknown; landed?: unknown; days?: unknown };
  if (typeof key !== 'string' || typeof title !== 'string' || typeof type !== 'string' || typeof column !== 'string') return undefined;
  if (!Array.isArray(days) || !days.every((day): day is string => typeof day === 'string')) return null;
  return { key, title, type, column, landed: landed === true, days };
}

/**
 * Reads the tickets a month's sessions name from Hatch. The phone keeps no copy of past sessions, so it needs
 * signal, is never queued, and nothing of it is kept.
 */
export function createReadMonthTickets({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function readMonthTickets(query: MonthTicketsQuery): Promise<MonthTicketsResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ month: query.month, offsetMinutes: String(query.offsetMinutes) });
    const read = await api.call<{ tickets?: unknown; hidden?: unknown }>(`/api/me/work-sessions/tickets?${asked}`);
    if (read.kind === 'failed') return { kind: read.reason === 'hatch-failing' ? 'failed' : read.reason };
    if (read.kind !== 'ok' || typeof read.body !== 'object' || read.body === null || !Array.isArray(read.body.tickets)) return { kind: 'failed' };

    const { hidden } = read.body;
    if (typeof hidden !== 'number' || !Number.isInteger(hidden) || hidden < 0) return { kind: 'failed' };

    const tickets: MonthTicket[] = [];
    for (const entry of read.body.tickets) {
      const ticket = ticketIn(entry);
      if (ticket === null) return { kind: 'failed' };
      if (ticket !== undefined) tickets.push(ticket);
    }
    return { kind: 'ok', tickets, hidden };
  };
}
