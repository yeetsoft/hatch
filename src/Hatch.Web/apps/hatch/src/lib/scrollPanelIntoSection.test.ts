import { describe, expect, it } from 'vitest';
import { scrollOpenPanelIntoSection } from './scrollPanelIntoSection';

function rect(top: number, bottom: number): DOMRect {
  return { top, bottom, left: 0, right: 0, width: 0, height: bottom - top, x: 0, y: top, toJSON: () => ({}) };
}

/** A stand-in for the section: the tests run in Node, with no layout, so the numbers are the ones read from the phone. */
function build(section: { top: number; bottom: number; scrollHeight: number; clientHeight: number }, panel: { top: number; bottom: number } | null) {
  const el = {
    scrollTop: 0,
    scrollHeight: section.scrollHeight,
    clientHeight: section.clientHeight,
    getBoundingClientRect: () => rect(section.top, section.bottom),
    querySelector: (selector: string) =>
      panel && selector === '.hatch-menu__panel--open' ? { getBoundingClientRect: () => rect(panel.top, panel.bottom) } : null,
  };
  return el as unknown as HTMLElement;
}

describe('scrollOpenPanelIntoSection', () => {
  it('scrolls a panel that opens wholly below the section into view', () => {
    const el = build({ top: 112, bottom: 376, scrollHeight: 353, clientHeight: 264 }, { top: 376, bottom: 465 });
    scrollOpenPanelIntoSection(el);
    expect(el.scrollTop).toBe(97);
  });

  it('stops where the panel top meets the section top when the panel is taller than the section', () => {
    const el = build({ top: 112, bottom: 376, scrollHeight: 349, clientHeight: 264 }, { top: 148, bottom: 457 });
    scrollOpenPanelIntoSection(el);
    expect(el.scrollTop).toBe(36);
  });

  it('leaves a panel that already fits, a section that does not scroll, and a closed menu alone', () => {
    const fits = build({ top: 112, bottom: 376, scrollHeight: 353, clientHeight: 264 }, { top: 150, bottom: 300 });
    scrollOpenPanelIntoSection(fits);
    expect(fits.scrollTop).toBe(0);
    const still = build({ top: 112, bottom: 376, scrollHeight: 264, clientHeight: 264 }, { top: 376, bottom: 465 });
    scrollOpenPanelIntoSection(still);
    expect(still.scrollTop).toBe(0);
    const none = build({ top: 112, bottom: 376, scrollHeight: 353, clientHeight: 264 }, null);
    scrollOpenPanelIntoSection(none);
    expect(none.scrollTop).toBe(0);
  });
});
