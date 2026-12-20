import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { Standing } from '../lib/standing';

const controlled = vi.hoisted(() => ({ standing: { kind: 'clear' } as Standing }));

// The server snapshot is what a static render reads, so the store is
// stood in for here the way App.test.tsx does it; the store's own flips on
// `online` and `offline` are tested at lib/standing.test.ts.
vi.mock('../lib/useStanding', () => ({ useStanding: () => controlled.standing }));

import { HatchEntry, HatchLink } from './HatchEntry';

const draw = (standing: Standing) => {
  controlled.standing = standing;
  return renderToStaticMarkup(<HatchEntry />);
};

describe('<HatchEntry>', () => {
  beforeEach(() => {
    controlled.standing = { kind: 'clear' };
  });

  describe('with signal', () => {
    const markup = () => draw({ kind: 'clear' });

    it('is a plain anchor to the board, named and titled Hatch', () => {
      expect(markup()).toMatch(/^<a href="\/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch">/);
    });

    it('opens no new tab and carries no current state', () => {
      expect(markup()).not.toContain('target=');
      expect(markup()).not.toContain('rel=');
      expect(markup()).not.toContain('aria-current');
    });

    it('holds the mark, hidden from a screen reader', () => {
      expect(markup()).toMatch(/<svg[^>]*aria-hidden="true"[^>]*>/);
    });

    it('names no hex colour', () => {
      expect(markup()).not.toMatch(/#[0-9a-fA-F]{3,6}/);
    });

    it.each<Standing>([
      { kind: 'signed-out', waiting: 1 },
      { kind: 'sending', sent: 1, of: 2 },
      { kind: 'needs-you', aside: 1, sent: 0, of: 0 },
    ])('stays a link while the strip says $kind', (standing) => {
      expect(draw(standing)).toMatch(/^<a href="\/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch">/);
    });
  });

  describe('with no signal', () => {
    const markup = () => draw({ kind: 'no-signal', saved: 2 });

    it('has no address and is named for what it waits on', () => {
      const html = markup();
      expect(html).not.toContain('href');
      expect(html).toContain('role="img"');
      expect(html).toContain('aria-label="Hatch needs a connection"');
      expect(html).toContain('title="Hatch needs a connection"');
    });

    it('keeps its class, so its box stays, and the hidden mark', () => {
      const html = markup();
      expect(html).toContain('class="peck-hatch-entry"');
      expect(html).toMatch(/<svg[^>]*aria-hidden="true"[^>]*>/);
    });

    it('names no hex colour', () => {
      expect(markup()).not.toMatch(/#[0-9a-fA-F]{3,6}/);
    });
  });

  it('is a link again when signal returns', () => {
    const first = draw({ kind: 'clear' });
    const middle = draw({ kind: 'no-signal', saved: 0 });
    const last = draw({ kind: 'clear' });
    expect(middle).not.toEqual(first);
    expect(last).toEqual(first);
  });
});

describe('<HatchLink> in a browser tab', () => {
  const markup = renderToStaticMarkup(<HatchLink standalone={false} />);

  it('is a plain anchor to the board, named and titled Hatch', () => {
    expect(markup).toMatch(/^<a href="\/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch">/);
    expect(markup).not.toContain('target=');
  });
});

describe('<HatchLink> in an installed Peck', () => {
  const markup = renderToStaticMarkup(<HatchLink standalone />);

  it('still goes to the board', () => {
    expect(markup).toContain('href="/"');
  });

  it('opens outside Peck\'s window, without handing the page its opener', () => {
    expect(markup).toContain('target="_blank"');
    expect(markup).toContain('rel="noopener noreferrer"');
  });

  it('says where it goes, in its name and its title', () => {
    expect(markup).toContain('aria-label="Hatch, opens in the browser"');
    expect(markup).toContain('title="Hatch, opens in the browser"');
  });

  it('carries no current state', () => {
    expect(markup).not.toContain('aria-current');
  });
});

describe('<HatchEntry size>', () => {
  it('draws the mark at 28 unless asked for another size', () => {
    controlled.standing = { kind: 'clear' };
    expect(renderToStaticMarkup(<HatchEntry />)).toMatch(/<svg[^>]*width="28" height="28"/);
    expect(renderToStaticMarkup(<HatchEntry size={20} />)).toMatch(/<svg[^>]*width="20" height="20"/);
    controlled.standing = { kind: 'no-signal', saved: 1 };
    expect(renderToStaticMarkup(<HatchEntry size={20} />)).toMatch(/<svg[^>]*width="20" height="20"/);
  });
});
