const FOCUSABLE = 'a[href], button, input, select, textarea, [tabindex]:not([tabindex="-1"])';

/**
 * Where a Tab press should send the focus so it never leaves a sheet, or
 * `null` where the browser's own move already stays inside. A native
 * `<dialog>` makes the page behind inert, but its last control still hands
 * the focus on to the browser's own controls, so Tab and Shift+Tab are
 * wrapped at the two ends.
 */
export function wrapTab(focusable: readonly Element[], active: Element | null, shift: boolean): Element | null {
  if (focusable.length === 0) return null;
  const first = focusable[0];
  const last = focusable[focusable.length - 1];
  if (shift) return active === first || !active || !focusable.includes(active) ? last : null;
  return active === last || !active || !focusable.includes(active) ? first : null;
}

/** The controls in `root` that can take the focus now: not disabled, not hidden. */
export function focusablesIn(root: HTMLElement): HTMLElement[] {
  return [...root.querySelectorAll<HTMLElement>(FOCUSABLE)].filter(
    (el) => !(el as HTMLButtonElement).disabled && !el.hidden && el.getClientRects().length > 0,
  );
}
