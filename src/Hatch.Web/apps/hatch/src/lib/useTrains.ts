import { useCallback, useEffect, useRef, useState } from 'react';
import { getTrains } from '../api/client';
import { message } from './errors';
import { createLedger, pollWhileVisible } from './refresh';
import type { VisibilitySource } from './refresh';
import type { TrainsRead } from '../types';

/** How often the dialog reads again where the read gives no `bounds.shareSeconds`. */
export const DEFAULT_TRAINS_SECONDS = 5;

export interface TrainsState {
  /** The latest picture, or null before the first read has landed. Kept across a failed read. */
  read: TrainsRead | null;
  /** When `read` was last made, in milliseconds - moves with every read, even one that changed nothing. */
  readAt: number | null;
  /** When the newest read failed, or null where the newest read worked. */
  failedAt: number | null;
  /** Why the newest read failed. */
  error: string | null;
  /** The seconds between reads: the read's own `bounds.shareSeconds` where given. */
  everySeconds: number;
  /** Reads once now, as the dialog's "try again" does. */
  /** Reads again at once; settles when the read has. */
  retry: () => Promise<void>;
}

/**
 * Whatever of `next` is unchanged, as the object `prev` already holds.
 *
 * A read whose JSON equals the last gives back that same object, and a read where one project moved keeps
 * the others' objects, so a memoised line does not draw again for a fact it already shows.
 */
export function keepEqual(prev: TrainsRead | null, next: TrainsRead): TrainsRead {
  if (prev === null) return next;
  if (JSON.stringify(prev) === JSON.stringify(next)) return prev;
  const before = new Map(prev.trains.map((t) => [t.project, JSON.stringify(t)]));
  const held = new Map(prev.trains.map((t) => [t.project, t]));
  return {
    ...next,
    trains: next.trains.map((t) => (before.get(t.project) === JSON.stringify(t) ? held.get(t.project)! : t)),
    bounds: JSON.stringify(prev.bounds) === JSON.stringify(next.bounds) ? prev.bounds : next.bounds,
  };
}

/** What `readTrains` hands back: a way to stop, and a way to read once more at once. */
export interface TrainsReader {
  stop: () => void;
  load: () => Promise<void>;
}

/**
 * Reads the trains now and then every `everyMs` while the page is on screen, until stopped.
 *
 * Answers are kept by the latest-wins ledger `useLoaded` uses: an answer that is not the newest read is
 * dropped whole, and so is one still in flight when `stop` is called. A failure is told to `onFail` and
 * touches nothing else, so the caller's last picture stands.
 */
export function readTrains({
  get,
  everyMs,
  onRead,
  onFail,
  now = Date.now,
  doc,
}: {
  get: () => Promise<TrainsRead>;
  everyMs: number;
  onRead: (read: TrainsRead, at: number) => void;
  onFail: (error: string, at: number) => void;
  now?: () => number;
  doc?: VisibilitySource;
}): TrainsReader {
  const ledger = createLedger();
  const load = async () => {
    const ticket = ledger.begin();
    try {
      const next = await get();
      if (ledger.isCurrent(ticket)) onRead(next, now());
    } catch (err) {
      if (ledger.isCurrent(ticket)) onFail(message(err), now());
    }
  };
  const stopPolling = pollWhileVisible({ load: () => void load(), everyMs, doc });
  return {
    load,
    stop: () => {
      stopPolling();
      ledger.invalidate();
    },
  };
}

/**
 * The merge trains read, made while `open` and not otherwise: once on open, then every `shareSeconds` (five
 * where the read has not said) while the page is on screen, and never again once closed.
 *
 * A read that fails keeps the last picture and says when it failed, so the dialog can say how old the
 * picture is. A read that changed nothing keeps the picture's own object and moves only `readAt`.
 */
export function useTrains(open: boolean): TrainsState {
  const [read, setRead] = useState<TrainsRead | null>(null);
  const [readAt, setReadAt] = useState<number | null>(null);
  const [failedAt, setFailedAt] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);
  const reader = useRef<TrainsReader | null>(null);

  const everySeconds = read?.bounds.shareSeconds || DEFAULT_TRAINS_SECONDS;

  useEffect(() => {
    if (!open) return;
    const started = readTrains({
      get: getTrains,
      everyMs: everySeconds * 1000,
      onRead: (next, at) => {
        setRead((prev) => keepEqual(prev, next));
        setReadAt(at);
        setFailedAt(null);
        setError(null);
      },
      onFail: (why, at) => {
        setFailedAt(at);
        setError(why);
      },
    });
    reader.current = started;
    return () => {
      started.stop();
      reader.current = null;
    };
  }, [open, everySeconds]);

  const retry = useCallback(async () => {
    await reader.current?.load();
  }, []);

  return { read, readAt, failedAt, error, everySeconds, retry };
}
