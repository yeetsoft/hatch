/* The Peck mark.
   ---------------------------------------------------------------------------
   The done egg: an egg with a tick on it, in a box 20 wide and 24 tall. Two
   paths - the egg, filled, and the tick, a stroke with round ends - so any
   renderer draws it: a browser, a favicon cache, the rasteriser in
   apps/peck/scripts/generate-icons.mjs.

   This file is the geometry's one source. Peck's favicon and PNG icon set are
   generated from it by `npm run icons` in apps/peck, and brandAssets.test.ts
   there refuses a favicon that drifts. <PeckMark> (components/PeckMark.tsx,
   reached as `@hatch/ui/peckMarkIcon`) draws the same two paths in
   currentColor, with the tick cut out of the egg, or on the board's bar in
   Peck's orange (--peck-mark) with an ink tick drawn over it.

   It imports nothing, so Node can strip its types and run it from a script. */

export const PECK_MARK_VIEWBOX = '0 0 20 24';

export const PECK_MARK_EGG =
  'M10 1.6C5.7 1.6 2.3 8.2 2.3 13.5 2.3 18.4 5.7 22.4 10 22.4s7.7-4 7.7-8.9C17.7 8.2 14.3 1.6 10 1.6z';

/** A stroke, PECK_MARK_TICK_WIDTH wide, with round caps and joins. */
export const PECK_MARK_TICK = 'm6.2 13.6 2.6 2.6 5-5.4';

export const PECK_MARK_TICK_WIDTH = 2.2;

/** The icon's tile, and the tick on it. Literals here and below because this
    file generates assets fetched outside any document, where no token is in
    scope. */
export const PECK_ICON_TILE = '#ff5a1f';

/** The egg on the tile. */
export const PECK_ICON_INK = '#14120f';

/* The egg's box, 20 by 24, at three times its size and centred on the
   100x100 tile. Its farthest point is 31.2 from the centre, inside the 40 the
   maskable icon spec guarantees visible. */
const ICON_EGG_TRANSFORM = 'translate(20 14) scale(3)';

/** The tile's corner radius where the icon is shown as it is. */
const ICON_CORNER = 24;

export interface PeckIconSvgOptions {
  /** Width and height, in pixels. Omitted, the file scales to its box. */
  size?: number;
  /** `rounded` for an icon shown as it is, with transparent corners; `square`
      for one the platform masks itself - the maskable PWA icon and the Apple
      touch icon - where the tile runs to every edge. */
  shape: 'rounded' | 'square';
  /** A leading comment, for a generated file that should say where it came
      from. */
  comment?: string;
}

/** The app icon as an SVG document: an ink egg on the tile, ticked in the
    tile's colour. The favicon and the icon rasteriser both take this. */
export function peckIconSvg({ size, shape, comment }: PeckIconSvgOptions): string {
  const dims = size === undefined ? '' : ` width="${size}" height="${size}"`;
  const corner = shape === 'rounded' ? ` rx="${ICON_CORNER}"` : '';
  const head = comment === undefined ? '' : `<!-- ${comment} -->\n`;
  return (
    `${head}<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"${dims}>` +
    `<rect width="100" height="100"${corner} fill="${PECK_ICON_TILE}"/>` +
    `<g transform="${ICON_EGG_TRANSFORM}">` +
    `<path d="${PECK_MARK_EGG}" fill="${PECK_ICON_INK}"/>` +
    `<path d="${PECK_MARK_TICK}" fill="none" stroke="${PECK_ICON_TILE}" stroke-width="${PECK_MARK_TICK_WIDTH}" stroke-linecap="round" stroke-linejoin="round"/>` +
    `</g></svg>\n`
  );
}
