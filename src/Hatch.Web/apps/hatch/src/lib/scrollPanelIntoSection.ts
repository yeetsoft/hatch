/** The panel slides in from a few pixels above its place as it opens, so it is measured a little short. */
const SLACK = 8;

/**
 * The phone's Filters section scrolls inside itself on the pinned board (App.css), and a
 * menu panel opens under its trigger, so it can open below the section's visible edge
 * or half past it. This moves the section's own scroll, and nothing above it, just far
 * enough to show the open panel - never so far that the panel's top passes the section's.
 * A section that does not scroll is left alone.
 */
export function scrollOpenPanelIntoSection(section: HTMLElement): void {
  if (section.scrollHeight <= section.clientHeight) return;
  const panel = section.querySelector('.hatch-menu__panel--open');
  if (!panel) return;
  const p = panel.getBoundingClientRect();
  const s = section.getBoundingClientRect();
  if (p.bottom + SLACK > s.bottom) section.scrollTop += Math.min(p.bottom + SLACK - s.bottom, Math.max(0, p.top - s.top));
  else if (p.top < s.top) section.scrollTop -= s.top - p.top;
}
