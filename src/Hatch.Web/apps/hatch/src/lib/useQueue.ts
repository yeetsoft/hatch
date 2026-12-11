import { useCallback, useState } from 'react';
import { getProjects, getQueue } from '../api/client';
import { message } from './errors';
import { isRefusedRunner } from './queue';
import type { ProjectTrainAct, QueueEntry } from '../types';

export type QueueStatus = 'idle' | 'loading' | 'error' | 'ready';

export interface QueueState {
  status: QueueStatus;
  queue: QueueEntry[];
  /** Each project's stored last train act by project key, read beside the pass. Empty where the
      projects read failed - the queue never fails for it - or nobody has acted. */
  acts: ReadonlyMap<string, ProjectTrainAct>;
  error: string | null;
  /** Whose reading is on screen - `null` is board-wide, the default. */
  runner: string | null;
  /** Asks Hatch for the pass again, as whichever runner is currently chosen.
      Not called on its own - the modal that owns this hook calls it when it
      opens, not on a timer. */
  load: () => Promise<void>;
  /** Chooses a runner (or `null`, for board-wide) and reads its pass in one
      step. */
  choose: (runner: string | null) => Promise<void>;
}

/**
 * The one piece of state behind the queue control and its modal.
 *
 * Unlike {@link ../lib/useUtilization.useUtilization}, this never fetches on
 * its own: there is no effect here and no poll. The board behind the modal
 * already polls every 30s, and a queue read nobody asked to see is a request
 * for nothing - so this hook only exposes `load`, which `QueueControl` calls
 * the moment the modal opens, and which the modal's own "Refresh" button
 * calls again from inside.
 */
export function useQueue(): QueueState {
  const [status, setStatus] = useState<QueueStatus>('idle');
  const [queue, setQueue] = useState<QueueEntry[]>([]);
  const [acts, setActs] = useState<ReadonlyMap<string, ProjectTrainAct>>(new Map());
  const [error, setError] = useState<string | null>(null);
  const [runner, setRunner] = useState<string | null>(null);

  const readQueue = useCallback(async (asRunner: string | null) => {
    setStatus('loading');
    try {
      // The last acts ride beside the pass; a failed projects read leaves them empty and says nothing.
      const [entries, projects] = await Promise.all([getQueue(asRunner, true, false), getProjects().catch(() => [])]);
      setQueue(entries);
      setActs(new Map(projects.flatMap((p) => (p.trainDriver ? [[p.key, p.trainDriver] as const] : []))));
      setStatus('ready');
    } catch (err) {
      if (isRefusedRunner(err, asRunner !== null)) setRunner(null);
      setError(message(err));
      setStatus('error');
    }
  }, []);

  const load = useCallback(async () => {
    await readQueue(runner);
  }, [readQueue, runner]);

  const choose = useCallback(
    (next: string | null) => {
      setRunner(next);
      return readQueue(next);
    },
    [readQueue],
  );

  return { status, queue, acts, error, runner, load, choose };
}
