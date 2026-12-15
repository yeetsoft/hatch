import type { Api } from './api';

/** A ticket the search offers: the key, its title and the column it stands in. */
export type FoundTicket = { key: string; title: string; column: string };

export type FindResult =
  | { kind: 'ok'; tickets: FoundTicket[] }
  /** The browser says offline, or Hatch could not be reached. Nothing was found, and nothing was wrong. */
  | { kind: 'no-signal' }
  /** Hatch answered and it was not an answer to read. */
  | { kind: 'failed' };

/** What a search may be told: `landed` offers tickets that have landed, which a todo's wait never wants. */
export type FindOptions = { landed?: boolean };

/** The most tickets one search lists. */
export const MOST_TICKETS = 20;

type GoToRow = { key?: unknown; title?: unknown; outOfScope?: unknown; statusId?: unknown; statusName?: unknown };
type StatusRow = { id?: unknown; isTerminal?: unknown; isDeferred?: unknown };

/**
 * Finds tickets by a key, a number or title words, through the board's own quick
 * find (`GET /api/go-to`), which names each ticket's column. A ticket that has
 * landed - in a terminal or a deferred column - is left out, as is one the
 * person's scope does not reach: a todo cannot wait on either.
 *
 * With `{ landed: true }` a ticket that has landed is offered too, and the statuses are not read: a ticket is
 * named in a note whether or not it has landed. The scope rule is the same.
 *
 * Which columns have landed is read from `GET /api/statuses` once, and again only
 * when a ticket stands in a column that read did not name.
 */
const found = (row: GoToRow): FoundTicket => ({
  key: String(row.key),
  title: typeof row.title === 'string' ? row.title : '',
  column: typeof row.statusName === 'string' ? row.statusName : '',
});

export function createFindTickets({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  // Column id to whether a ticket there has landed; filled by the first read.
  let landed: Map<number, boolean> | null = null;

  async function readStatuses(): Promise<'ok' | 'no-signal' | 'failed'> {
    const read = await api.call<StatusRow[]>('/api/statuses');
    if (read.kind === 'failed') return read.reason === 'no-signal' ? 'no-signal' : 'failed';
    if (read.kind !== 'ok' || !Array.isArray(read.body)) return 'failed';
    landed = new Map(read.body.flatMap((row) => (typeof row.id === 'number' ? [[row.id, row.isTerminal === true || row.isDeferred === true] as const] : [])));
    return 'ok';
  }

  return async function findTickets(query: string, options: FindOptions = {}): Promise<FindResult> {
    const wanted = query.trim();
    if (wanted === '') return { kind: 'ok', tickets: [] };
    if (!isOnline()) return { kind: 'no-signal' };

    const read = await api.call<{ rows?: GoToRow[] }>(`/api/go-to?q=${encodeURIComponent(wanted)}&limit=${MOST_TICKETS}`);
    if (read.kind === 'failed') return read.reason === 'no-signal' ? { kind: 'no-signal' } : { kind: 'failed' };
    if (read.kind !== 'ok' || !Array.isArray(read.body?.rows)) return { kind: 'failed' };
    const rows = read.body.rows;

    const stands = rows.filter((row) => row.outOfScope !== true && typeof row.key === 'string' && row.key !== '');
    if (options.landed === true) return { kind: 'ok', tickets: stands.map(found) };
    const unread = () => stands.some((row) => typeof row.statusId !== 'number' || !landed?.has(row.statusId));
    if (stands.length > 0 && unread()) {
      const statuses = await readStatuses();
      if (statuses !== 'ok') return { kind: statuses };
    }

    const tickets = stands.flatMap((row) => {
      if (typeof row.statusId === 'number' && landed?.get(row.statusId) === true) return [];
      return [found(row)];
    });
    return { kind: 'ok', tickets };
  };
}
