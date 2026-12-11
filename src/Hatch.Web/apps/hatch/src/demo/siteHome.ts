/** Where the site's home page is, from the demo's base: `/hatch/demo/` is `/hatch/`, `/` is `/`. */
export function siteHomeFrom(base: string): string {
  const withSlash = base.endsWith('/') ? base : `${base}/`;
  return withSlash.replace(/demo\/$/, '');
}
