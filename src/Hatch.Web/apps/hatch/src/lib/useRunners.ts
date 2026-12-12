import { useCallback, useEffect, useState } from 'react';
import { getAllRunners, getRunnerByName, getRunners } from '../api/client';
import type { Runner } from '../types';
import { pollWhileVisible } from './refresh';

/** How often the page re-asks while its tab is on screen. Shorter than the
    nav battery's thirty seconds because this is a control surface somebody is
    watching while they press something: a Pause that took thirty seconds to
    show as paused would read as a button that did nothing. */
export const POLL_MS = 20 * 1000;

export interface RunnersState {
  /** Null until the first answer arrives; an empty list afterwards is a Hatch
      nothing has spoken to lately, which is a different thing and reads as
      one. */
  runners: Runner[] | null;
  /** What went wrong, or null. Unlike the nav battery this does say so: a page
      whose whole purpose is control must not draw a stale row as though it were
      current. */
  error: string | null;
  /** Ask again now - after a press, so the row shows what was just asked for
      without waiting out the interval. */
  reload: () => Promise<void>;
}

/**
 * The runners, kept current.
 *
 * Three things move it, exactly as `useUtilization` is moved and for the same
 * reasons: the first load, an interval, and the tab coming back into view. A
 * hidden tab asks nothing, however long it stays hidden, and asks once at once
 * when it is shown, so a tab brought forward after an hour shows a current
 * page. Focus is not enough on its own, because a tab revealed without being
 * clicked is never focused.
 *
 * A runner changes on its own, all night, which is the whole reason there is a
 * page for one - and the board polls for the same reason. The runners page asks
 * more often (20 s to the board's 30 s) because it is a control surface
 * somebody presses, not a view they glance at.
 *
 * `enabled` is for `QueueControl`, which is mounted on the board all the time:
 * its modal must not poll while closed, so turning this false clears the timer
 * and the listener and turning it true reads at once, if the tab is on
 * screen.
 *
 * `all` reads every runner, revoked and gone ones included, for the runners
 * page; left false it reads the live ones, which is what the board wants. Either
 * way each runner carries its live sessions alone: the past of one runner is
 * `useRunner`'s read.
 */
export function useRunners(enabled = true, all = false): RunnersState {
  const [runners, setRunners] = useState<Runner[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setRunners(await (all ? getAllRunners() : getRunners()));
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'the runners could not be read');
    }
  }, [all]);

  useEffect(() => {
    if (!enabled) return;

    return pollWhileVisible({ load: () => void load(), everyMs: POLL_MS });
  }, [load, enabled]);

  return { runners, error, reload: load };
}

export interface RunnerState {
  /** The runner as its own read answered it, every session included - or null
      until that read lands, and while the name is not the one it was read for. */
  runner: Runner | null;
  /** What went wrong with the last read, or null. */
  error: string | null;
  /** Ask again now, for the name this hook was last given. */
  reload: () => Promise<void>;
}

/**
 * One runner, read whole and kept current, for the runners page's detail: the
 * list read leaves out ended sessions, and this is where they come from.
 *
 * It moves as `useRunners` does - the first read, the interval, the tab coming
 * back into view - and only while `name` is given. The answer is kept with the
 * name it was read for and returned only while that name is the current one,
 * so moving from one runner to the next never draws the last one's sessions. A
 * failed read keeps the last answer and says so in `error`.
 */
export function useRunner(name: string | undefined): RunnerState {
  const [read, setRead] = useState<Runner | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (name === undefined) return;

    try {
      setRead(await getRunnerByName(name));
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : `${name} could not be read`);
    }
  }, [name]);

  useEffect(() => {
    if (name === undefined) return;

    return pollWhileVisible({ load: () => void load(), everyMs: POLL_MS });
  }, [load, name]);

  return { runner: read !== null && read.name === name ? read : null, error: name === undefined ? null : error, reload: load };
}
