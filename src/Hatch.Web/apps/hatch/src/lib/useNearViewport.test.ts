import { describe, expect, it } from 'vitest';
import { NEAR_MARGIN, scrollerOf } from './useNearViewport';

type Node = { name: string; overflow: string; parentElement: Node | null };
const node = (name: string, overflow: string, parentElement: Node | null): Node => ({ name, overflow, parentElement });

describe('scrollerOf', () => {
  it('finds the nearest ancestor that scrolls, never the element itself', () => {
    const page = node('page', 'auto', null);
    const column = node('column', 'visible', page);
    const marker = node('marker', 'scroll', column);

    expect(scrollerOf(marker, (n) => n.overflow)?.name).toBe('page');
  });

  it('answers null where nothing above scrolls, so the page itself is the root', () => {
    const body = node('body', 'visible', null);
    const column = node('column', 'hidden', body);
    const marker = node('marker', 'visible', column);

    expect(scrollerOf(marker, (n) => n.overflow)).toBeNull();
  });

  it('counts overlay scrolling as scrolling', () => {
    const page = node('page', 'overlay', null);
    expect(scrollerOf(node('marker', 'visible', page), (n) => n.overflow)?.name).toBe('page');
  });
});

describe('NEAR_MARGIN', () => {
  it('looks a screen-ish ahead, in pixels the observer accepts', () => {
    expect(NEAR_MARGIN).toMatch(/^\d+px$/);
  });
});
