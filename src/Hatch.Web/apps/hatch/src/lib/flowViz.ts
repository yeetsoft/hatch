import { getBoard, getBoardTrimmed, getQueue } from '../api/client';
import { message } from './errors';
import type { ParkedMode } from './parkingLot';
import type { Board, QueueEntry } from '../types';

/** The board, extended with flow-viz's own queue read landed beside it under
    one ledger. `queue`/`queueError` are optional so a plain board answer
    (flow-viz off) satisfies this shape carrying neither. */
export type FlowBoard = Board & { queue?: QueueEntry[] | null; queueError?: string | null };

/**
 * The board and the work queue, read together and landed in one answer.
 *
 * Both reads run at once with `Promise.all`. A board read that fails still
 * throws - there is nothing to draw without it. A queue read that fails is
 * caught here instead: the board still lands, `queue` is null (never the
 * last good queue) and the failure's sentence is `queueError`, for
 * `BoardPage` to show beside the board's own error line.
 *
 * `getQueue` is called with no runner, with takers - the board-wide read
 * `useQueue` defaults to, not a per-runner one; `FlowVizControl` offers no
 * runner picker. Takers lets `flowBand` tell a clear or in-line row no live
 * runner can take from one some runner can.
 */
export async function readFlowBoard(
  getBoard: () => Promise<Board>,
  getQueue: () => Promise<QueueEntry[]>,
): Promise<Board & { queue: QueueEntry[] | null; queueError: string | null }> {
  const [board, queueAnswer] = await Promise.all([
    getBoard(),
    getQueue().then(
      (queue): { queue: QueueEntry[] | null; queueError: string | null } => ({ queue, queueError: null }),
      (err: unknown): { queue: QueueEntry[] | null; queueError: string | null } => ({
        queue: null,
        queueError: message(err),
      }),
    ),
  ]);

  return { ...board, ...queueAnswer };
}

/** Stable across renders, so `useLoaded`'s effect does not re-run on every
    one of them - see `lib/useLoaded.ts`'s own doc comment on `load`. */
export const getFlowBoard = () => readFlowBoard(getBoard, () => getQueue(null, true, false));

const readTrimmed = (full: readonly number[], parked?: ParkedMode) =>
  parked ? getBoardTrimmed(full, parked) : getBoardTrimmed(full);

/** `getFlowBoard` over the limited board, with the columns in `full` whole. */
export const getFlowBoardTrimmed = (full: readonly number[] = [], parked?: ParkedMode) =>
  readFlowBoard(() => readTrimmed(full, parked), () => getQueue(null, true, false));

const loaders = new Map<string, () => Promise<FlowBoard>>();

/** The board read to use: with the queue beside it while the flow view or the
    Blocked switch needs the queue, the board alone otherwise; and always
    limited, each Done and limited column to its first cards, except the
    columns in `full`, which a person pressed "Show all" on and which come
    whole. `parked` is what the read asks about parked cards (lib/parkingLot.ts),
    nothing where absent. The same set in any order gives the same function, cached
    here, so the reference stays stable for `useLoaded`. */
export const boardLoader = (queueing: boolean, full: ReadonlySet<number>, parked?: ParkedMode) => {
  const ids = [...full].sort((a, b) => a - b);
  const key = `${queueing}:${parked ?? ''}:${ids.join(',')}`;
  let loader = loaders.get(key);
  if (!loader) {
    loader = queueing ? () => getFlowBoardTrimmed(ids, parked) : () => readTrimmed(ids, parked);
    loaders.set(key, loader);
  }
  return loader;
};
