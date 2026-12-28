/* The browser's own chrome in a holiday look: the tab icon wears the costume,
   and the status bar takes the bar's colour.
   ---------------------------------------------------------------------------
   The icon is the house mark's blue egg in the day's costume, built here as a
   data: URL. No file on disk changes, so the installed app's icon stays. */
import { HATCH_MARK_GRADIENT } from '../../brand/hatchMark';
import { refreshThemeColor } from '../themeStore';
import { costumeNodes, type EggCostume, type SvgNode } from './egg';
import { eggOf } from './looks';

/* The house mark's own link. It is SVG; a host page's PNG icons (Swagger UI's) keep theirs. */
const ICON_SELECTOR = 'link[rel~="icon"][type="image/svg+xml"]';

/* Where the link's own href waits while the costume is on. */
const HOUSE_ATTR = 'data-house-href';

/** Gives a custom property's value, for a picture that is drawn outside the document. */
type Resolve = (token: string) => string;

const escapeAttr = (value: string) => value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');

function markup(node: SvgNode, resolve: Resolve): string {
  const style = Object.entries(node.style ?? {})
    .map(([name, value]) => `${name}:${value.replace(/var\((--[\w-]+)\)/g, (_, token: string) => resolve(token))}`)
    .join(';');
  const attrs = Object.entries(style ? { ...node.attrs, style } : node.attrs)
    .map(([name, value]) => ` ${name}="${escapeAttr(value)}"`)
    .join('');
  if (!node.children) return `<${node.tag}${attrs}/>`;
  return `<${node.tag}${attrs}>${node.children.map((child) => markup(child, resolve)).join('')}</${node.tag}>`;
}

/**
 * The costumed egg as an SVG document. A tab icon has no room outside its box,
 * so the whole figure, hat and all, is drawn at three quarters of the size. The
 * shell keeps the house blue: the bar's warm white would vanish on a light tab strip.
 */
export function tabIconSvg(costume: EggCostume, resolve: Resolve): string {
  const egg = costumeNodes(costume, 'tab', HATCH_MARK_GRADIENT)
    .map((node) => markup(node, resolve))
    .join('');
  return (
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">' +
    `<g fill="url(#tab)" transform="translate(13 19) scale(0.74)">${egg}</g></svg>`
  );
}

function dressIcon(look: string | null): void {
  const link = document.head.querySelector<HTMLLinkElement>(ICON_SELECTOR);
  if (!link) return;

  const house = link.getAttribute(HOUSE_ATTR);
  const egg = look === null ? undefined : eggOf(look);
  // A quiet look's egg is bare, so the tab keeps the house icon.
  const costume = egg?.over.length ? egg : undefined;
  if (!costume) {
    if (house !== null) link.setAttribute('href', house);
    return;
  }
  if (house === null) link.setAttribute(HOUSE_ATTR, link.getAttribute('href') ?? '/favicon.svg');
  const style = getComputedStyle(document.documentElement);
  const svg = tabIconSvg(costume, (token) => style.getPropertyValue(token).trim());
  link.setAttribute('href', `data:image/svg+xml,${encodeURIComponent(svg)}`);
}

/** Dresses the tab for `look`, or undresses it for null. Call it once `data-holiday` says the same. */
export function dressTab(look: string | null): void {
  if (typeof document === 'undefined' || !document.head || typeof getComputedStyle !== 'function') return;
  dressIcon(look);
  refreshThemeColor();
}
