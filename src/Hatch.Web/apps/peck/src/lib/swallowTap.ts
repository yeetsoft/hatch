/** How long after a lift ends the page refuses a click. dnd-kit refuses one for 50ms; a finger that stayed inside its slop is tapped later than that. */
export const SWALLOW_TAP_MS = 350;

type Window = { end: () => void; extend: (ms: number) => void };

/** The window each target has open, so a second ask lengthens the first rather than stacking a listener on it. */
const open = new Map<EventTarget, Window>();

/**
 * Refuses the next clicks on `target` for `ms`, ahead of everything else: a
 * capture-phase listener, so a row's own link never sees the tap that let go
 * of it. A row lifted and put down in place is a drop, never a tap, and
 * without this the browser sends the tap on after the drop and opens the
 * todo. Asked again inside the window, the window starts over. Returns a
 * function that ends it early.
 */
export function swallowTap(target: EventTarget = window, ms: number = SWALLOW_TAP_MS): () => void {
  const running = open.get(target);
  if (running) {
    running.extend(ms);
    return running.end;
  }

  const options: AddEventListenerOptions = { capture: true };
  const stop = (event: Event) => {
    event.preventDefault();
    event.stopImmediatePropagation();
  };
  let timer: ReturnType<typeof setTimeout>;
  const end = () => {
    clearTimeout(timer);
    target.removeEventListener('click', stop, options);
    open.delete(target);
  };
  const extend = (more: number) => {
    clearTimeout(timer);
    timer = setTimeout(end, more);
  };

  target.addEventListener('click', stop, options);
  extend(ms);
  open.set(target, { end, extend });
  return end;
}
