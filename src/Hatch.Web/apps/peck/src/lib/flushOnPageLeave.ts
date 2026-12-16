/**
 * Sends a choice still inside its undo window when the page itself goes away.
 *
 * A route change runs React's cleanup, but a reload, a closed tab or a hard
 * load runs none, so a choice held in React state was dropped (HA-3371).
 * `keep.ts` does the same for its own holds on `pagehide`, and on the tab going
 * hidden, which is the last thing a phone browser reliably says. Best effort:
 * the browser may stop before the send finishes.
 */

export type LeavePage = {
  document: Pick<Document, 'addEventListener' | 'removeEventListener' | 'visibilityState'>;
  addEventListener: (type: 'pagehide', listener: () => void) => void;
  removeEventListener: (type: 'pagehide', listener: () => void) => void;
};

/** Calls `flush` on `pagehide` and when the tab goes hidden. Returns the function that stops listening. */
export function flushOnPageLeave(page: LeavePage, flush: () => void): () => void {
  const hidden = () => {
    if (page.document.visibilityState === 'hidden') flush();
  };
  page.addEventListener('pagehide', flush);
  page.document.addEventListener('visibilitychange', hidden);
  return () => {
    page.removeEventListener('pagehide', flush);
    page.document.removeEventListener('visibilitychange', hidden);
  };
}
