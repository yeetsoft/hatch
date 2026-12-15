// The demo's half of a deep link. The site's 404 page sends a miss under demo/
// here as `?demo-path=<the address>` (apps/site/src/demoHandOff.ts, which holds
// the other copy of the name); this puts the address back before the router
// reads it, so the page opens as it was typed.

/** The query parameter that carries the address. Written in both apps; a site test holds them equal. */
export const DEMO_PATH_PARAM = 'demo-path';

/**
 * Restores the address in `demo-path`, when it lies under `base` and is not a
 * protocol-relative `//host`. A foreign value is dropped, keeping `base`.
 * Does nothing when there is no parameter.
 */
export function restoreDemoPath(
  location: Pick<Location, 'search'>,
  history: Pick<History, 'replaceState'>,
  base: string,
): void {
  const value = new URLSearchParams(location.search).get(DEMO_PATH_PARAM);
  if (value === null) return;
  const ours = value.startsWith(base) && !value.startsWith('//') && !value.startsWith('/\\');
  history.replaceState(null, '', ours ? value : base);
}
