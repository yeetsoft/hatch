import { isBoardPath } from '../lib/basename';

/**
 * Whether an anchor's `href` leads somewhere the demo cannot answer: a path on
 * this origin that is neither a board route nor under the demo's own base - so
 * `/peck/`, `/auth/`, `/api/...` and `/runner` in the docs' prose. `base` is the
 * build's, with or without its trailing slash.
 */
export function isInertHref(href: string, base: string): boolean {
  if (href[0] !== '/' || href[1] === '/') return false;
  if (isBoardPath(href)) return false;
  const root = base.replace(/\/+$/, '');
  if (root === '') return true;
  return href !== root && !href.startsWith(`${root}/`) && !href.startsWith(`${root}?`) && !href.startsWith(`${root}#`);
}

const MARK = 'data-demo-inert';

/** Marks every anchor under `root` that cannot be answered, and clears the mark where it no longer applies. */
export function markInertLinks(root: ParentNode, base: string): void {
  for (const a of root.querySelectorAll('a[href]')) {
    // The banner's own link goes to the site, which is the one way out.
    if (a.closest('.demo-banner')) continue;
    const inert = isInertHref(a.getAttribute('href') ?? '', base);
    if (inert === a.hasAttribute(MARK)) continue;
    if (inert) {
      a.setAttribute(MARK, '');
      a.setAttribute('aria-disabled', 'true');
      a.setAttribute('tabindex', '-1');
    } else {
      a.removeAttribute(MARK);
      a.removeAttribute('aria-disabled');
      a.removeAttribute('tabindex');
    }
  }
}

/** Keeps `markInertLinks` true as the app draws. Returns the call that stops it. */
export function watchInertLinks(root: Node & ParentNode, base: string): () => void {
  markInertLinks(root, base);
  const observer = new MutationObserver(() => markInertLinks(root, base));
  observer.observe(root, { childList: true, subtree: true, attributes: true, attributeFilter: ['href'] });
  return () => observer.disconnect();
}
