import type { StandingTimers } from './standing';

export type LingerTimers = Pick<StandingTimers, 'setTimeout' | 'clearTimeout'>;

export type Linger = {
  /** Tells it whether the thing is so now. */
  see(active: boolean): void;
  /** Whether it is still lingering. */
  on(): boolean;
  stop(): void;
};

/**
 * On for `ms` from when something is first seen to have become so, then off, and
 * `ended` is called. The first thing seen is only where it starts: something
 * already so then did not happen while anybody was looking, and lingers not at
 * all. What stops being so inside the `ms` lingers on to the end of them.
 */
export function createLinger(ms: number, timers: LingerTimers, ended: () => void): Linger {
  let was: boolean | null = null;
  let timer: unknown = null;

  function stop() {
    if (timer !== null) timers.clearTimeout(timer);
    timer = null;
  }

  return {
    see(active) {
      const became = was === false && active;
      was = active;
      if (!became) return;
      stop();
      timer = timers.setTimeout(() => {
        timer = null;
        ended();
      }, ms);
    },
    on: () => timer !== null,
    stop,
  };
}
