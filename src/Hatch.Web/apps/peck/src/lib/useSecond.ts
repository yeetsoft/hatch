import { useEffect, useState } from 'react';

const TICK_MS = 1000;

/**
 * The current moment in ms, drawn afresh every second while `on`, and at once when the page comes back to
 * the front: a locked phone throttles timers, so the next draw must not wait for one. It is only the
 * prompt to draw; a clock reads the time from its start on each draw and never counts the ticks.
 */
export function useSecond(on: boolean = true): number {
  const [, draw] = useState(0);

  useEffect(() => {
    if (!on) return;
    const redraw = () => draw((count) => count + 1);
    const timer = setInterval(redraw, TICK_MS);
    const visible = () => {
      if (document.visibilityState === 'visible') redraw();
    };
    document.addEventListener('visibilitychange', visible);
    return () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', visible);
    };
  }, [on]);

  // The time is read at the draw on purpose: a state set by the tick would be stale for a first draw, as after a reload.
  // eslint-disable-next-line react-hooks/purity
  return Date.now();
}
