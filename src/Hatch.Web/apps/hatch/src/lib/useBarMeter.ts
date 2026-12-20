import { useLayoutEffect, useRef } from 'react';
import type { RefObject } from 'react';
import { flushSync } from 'react-dom';
import { learn, pickStep } from './barFold';
import type { FoldTable } from './barFold';
import { useBarFold } from './useBarFold';

const px = (value: string) => Number.parseFloat(value) || 0;

/** The room one side of the bar asks for: its in-flow children and the gaps between them. */
function sideNeed(side: Element): number {
  let width = 0;
  let count = 0;
  for (const child of side.children) {
    const style = getComputedStyle(child);
    if (style.display === 'none' || style.position === 'absolute' || style.position === 'fixed') continue;
    /* The compact project control is the one that gives way, so it asks only
       for the least it may be, not for what it happens to be drawn at. */
    width += child.classList.contains('hatch-scope-control--compact')
      ? px(style.minWidth)
      : child.getBoundingClientRect().width;
    count += 1;
  }
  return width + Math.max(0, count - 1) * px(getComputedStyle(side).columnGap);
}

/** The width the bar needs as it is drawn. The gap between its two sides is left out: it may close. */
function barNeed(inner: Element, sides: Element[]): number {
  const style = getComputedStyle(inner);
  return sides.reduce((sum, side) => sum + sideNeed(side), px(style.paddingLeft) + px(style.paddingRight));
}

/**
 * Measures the top bar inside `app` and sets the fold step that fits it
 * (lib/barFold.ts).
 *
 * It measures after every render of its caller, in a layout effect, so a step
 * is set and drawn again before anything is painted; and whenever the bar or
 * something in it changes size. `content` names what the bar holds: when it
 * changes, what was learned about each step's width is dropped.
 */
export function useBarMeter(app: RefObject<HTMLElement | null>, content: string): void {
  const { step, setStep } = useBarFold();
  const held = useRef<{ content: string; table: FoldTable | null }>({ content, table: null });
  /* The step the bar should be at, as it is drawn now; null where the one it is at will do. */
  const wanted = useRef<() => number | null>(() => null);

  useLayoutEffect(() => {
    wanted.current = () => {
      const inner = app.current?.querySelector('.hatch-topbar__inner');
      if (!inner) return null;
      // No width is no layout: the bar is not drawn on paper.
      const available = inner.getBoundingClientRect().width;
      if (available === 0) return null;

      if (held.current.content !== content) held.current = { content, table: null };
      const sides = [...inner.querySelectorAll(':scope > .hatch-topbar__side')];
      const table = learn(held.current.table, step, barNeed(inner, sides));
      held.current.table = table;

      const next = pickStep(table, available);
      return next === step ? null : next;
    };
    const next = wanted.current();
    if (next !== null) setStep(next);
  });

  useLayoutEffect(() => {
    const inner = app.current?.querySelector('.hatch-topbar__inner');
    if (!inner || typeof ResizeObserver === 'undefined') return;
    const sides = [...inner.querySelectorAll(':scope > .hatch-topbar__side')];
    let frame = 0;

    /* Set and drawn before the frame is painted, so no frame shows the bar
       unfolded. The observer is off while it is, and on again a frame later:
       resizing what it observes from inside its own callback is an error the
       browser reports on the window. */
    const remeasure = () => {
      const next = wanted.current();
      if (next === null) return;
      resized.disconnect();
      flushSync(() => setStep(next));
      observeSoon();
    };
    const resized = new ResizeObserver(remeasure);
    const observe = () => {
      resized.disconnect();
      for (const element of [inner, ...sides, ...sides.flatMap((side) => [...side.children])]) resized.observe(element);
    };
    const observeSoon = () => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(observe);
    };
    const changed = new MutationObserver(() => {
      remeasure();
      observeSoon();
    });

    observe();
    for (const side of sides) changed.observe(side, { childList: true });
    return () => {
      cancelAnimationFrame(frame);
      resized.disconnect();
      changed.disconnect();
    };
  }, [app, setStep]);
}
