/** The parts of a click this reads. A plain object in a test, a React event in the app. */
export interface ClickIntent {
  button?: number;
  metaKey?: boolean;
  ctrlKey?: boolean;
  shiftKey?: boolean;
  altKey?: boolean;
}

/**
 * Whether a click on a link is the app's to take over, rather than the
 * browser's: a row is an `<a>` so copy-link, middle-click and open-in-new-tab
 * still work, and only the plain, unmodified, primary-button click opens the
 * page in place. The same line `apps/hatch`'s `pointer.ts` draws.
 */
export const isPlainClick = (event: ClickIntent): boolean =>
  (event.button ?? 0) === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey;
