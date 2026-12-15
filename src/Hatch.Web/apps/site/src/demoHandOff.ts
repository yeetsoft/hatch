/* The 404 page's half of a deep link into the demo. The site is static files,
   so `demo/issues/HA-1` is a miss, and Pages answers a miss with 404.html. That
   page hands the address to the demo's own page, which restores it once its
   router is up (apps/hatch/src/demo/deepLink.ts). Pure, so a test can hold it. */

/** The query parameter that carries the address. Written in both apps; a test holds them equal. */
export const DEMO_PATH_PARAM = 'demo-path'

export interface Where {
  pathname: string
  search: string
  hash: string
}

/**
 * Where to send a visitor whose address is a miss under the demo, or null when
 * the 404 page should stay. `base` is the site's base, with both slashes.
 */
export function demoHandOff({ pathname, search, hash }: Where, base: string): string | null {
  const demo = `${base}demo/`
  if (!pathname.startsWith(demo)) return null
  // A missing asset (a script, an image) is a real 404, not a page to restore.
  if (/\./.test(pathname.slice(pathname.lastIndexOf('/') + 1))) return null
  // Already handed over once: a build with no demo would loop forever.
  if (new URLSearchParams(search).has(DEMO_PATH_PARAM)) return null
  return `${demo}?${DEMO_PATH_PARAM}=${encodeURIComponent(pathname + search + hash)}`
}
